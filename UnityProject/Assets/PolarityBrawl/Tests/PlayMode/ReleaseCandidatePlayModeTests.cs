using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.PlayMode
{
    [DefaultExecutionOrder(10000)]
    internal sealed class ReleaseCandidateCameraFrameSampler : MonoBehaviour
    {
        private PolarityArenaSession session;
        private Camera gameplayCamera;
        private Quaternion fixedRotation;
        private float fixedOrthoSize;
        private bool recording;

        public int SafeSamples { get; private set; }
        public int TotalSamples { get; private set; }
        public float MaximumRotationDrift { get; private set; }
        public float MaximumZoomDrift { get; private set; }

        public void Begin(PolarityArenaSession arenaSession, Camera camera, Quaternion rotation, float orthoSize)
        {
            session = arenaSession;
            gameplayCamera = camera;
            fixedRotation = rotation;
            fixedOrthoSize = orthoSize;
            SafeSamples = 0;
            TotalSamples = 0;
            MaximumRotationDrift = 0f;
            MaximumZoomDrift = 0f;
            recording = true;
        }

        public void Stop()
        {
            recording = false;
        }

        private void LateUpdate()
        {
            if (!recording || session == null || gameplayCamera == null) return;
            var viewport = gameplayCamera.WorldToViewportPoint(session.AperturePosition);
            if (viewport.x >= 0.35f && viewport.x <= 0.65f && viewport.y >= 0.45f && viewport.y <= 0.70f)
                SafeSamples++;
            TotalSamples++;
            MaximumRotationDrift = Mathf.Max(MaximumRotationDrift, Quaternion.Angle(fixedRotation, gameplayCamera.transform.rotation));
            MaximumZoomDrift = Mathf.Max(MaximumZoomDrift, Mathf.Abs(gameplayCamera.orthographicSize - fixedOrthoSize));
        }
    }

    [DefaultExecutionOrder(10000)]
    internal sealed class ReleaseCandidateCollisionProbe : MonoBehaviour
    {
        public int CollisionCallbackCount { get; private set; }
        public int ContactPointCount { get; private set; }
        public Rigidbody TraceBody;
        public Vector3 AccumulatedForce { get; private set; }
        public Vector3 VelocityBeforePhysics { get; private set; }
        public string ContactSnapshot { get; private set; }
        public int UpwardSupportContactCount { get; private set; }
        public float ContactSnapshotTime { get; private set; } = -1f;

        private void FixedUpdate()
        {
            if(TraceBody!=null)
            {
                VelocityBeforePhysics=TraceBody.linearVelocity;
                AccumulatedForce=TraceBody.GetAccumulatedForce();
            }
        }

        private void Trace(Collision collision)
        {
            if(TraceBody==null) return;
            if(ContactSnapshotTime!=Time.fixedTime){ContactSnapshotTime=Time.fixedTime;ContactSnapshot="";UpwardSupportContactCount=0;}
            ContactSnapshot+=$" [{collision.collider.name}; impulse={collision.impulse}; ";
            for(var n=0;n<Mathf.Min(8,collision.contactCount);n++)
            {var c=collision.GetContact(n);if(c.normal.y>.5f) UpwardSupportContactCount++;ContactSnapshot+=$"p={c.point},n={c.normal};";}
            ContactSnapshot+="]";
        }

        private void OnCollisionEnter(Collision collision)
        {
            CollisionCallbackCount++;
            ContactPointCount += collision.contactCount;
            Trace(collision);
        }

        private void OnCollisionStay(Collision collision)
        {
            CollisionCallbackCount++;
            ContactPointCount += collision.contactCount;
            Trace(collision);
        }
    }

    public sealed class ReleaseCandidatePlayModeTests
    {
        private PlayerProfile profileBefore;

        [SetUp]
        public void PrepareCompletedTutorial()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var tutorialDone = PlayerProfileModel.Copy(profileBefore);
            tutorialDone.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(tutorialDone);
        }

        [TearDown]
        public void RestoreTutorialPreference()
        {
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
        }

        private static IEnumerator LoadDowntownRuntime()
        {
            Time.timeScale=1f;
            var load=SceneManager.LoadSceneAsync("CityDowntown",LoadSceneMode.Single);
            while(!load.isDone) yield return null;
            yield return null;
            while(FrontendFlowController.Active==null || FrontendFlowController.Active.Route!=FrontendRoute.Home) yield return null;
            FrontendFlowController.Active.SetSelectedMode(FrontendMatchMode.Solo);
            FrontendFlowController.Active.BeginStartRequest();
            yield return null;
        }

        private static ArenaSceneBindings DowntownBindings()=>SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();

        [UnityTest,Timeout(120000)]
        public IEnumerator DowntownPartialTimberRespondsAndTiltCannotBypassFit()
        {
            yield return LoadDowntownRuntime();
            var session=DowntownBindings().session;
            var target=session.CollectibleBodies.First(b=>b.Collectible.definition.stableId=="dx-def-SingleTimber");
            foreach(var tilted in new[]{false,true})
            {
                session.RestartSession();
                foreach(var other in session.CollectibleBodies) if(other!=target) other.gameObject.SetActive(false);
                var opening=target.RequiredCaptureDiameter*.80f;
                session.SetApertureDiameterForValidation(opening*GrowthCurve.BaseDiameter/(2f*ApertureVisualContract.OuterRadius));
                if(tilted)
                {
                    target.Body.rotation=Quaternion.AngleAxis(35f,Vector3.forward)*target.SpawnRotation;
                    target.transform.rotation=target.Body.rotation;
                    Physics.SyncTransforms();
                    var raised=target.Body.position+Vector3.up*(.12f-target.WorldBounds.min.y);
                    target.Body.position=raised;target.transform.position=raised;
                    target.Body.angularVelocity=Vector3.forward*8f;target.Body.WakeUp();Physics.SyncTransforms();
                }
                var start=target.Body.position;var rotation=target.Body.rotation;
                var maxShift=0f;var maxTilt=0f;var minY=target.WorldBounds.min.y;
                for(var frame=0;frame<240;frame++)
                {
                    var center=target.WorldBounds.center;
                    // Sweep one edge, then retreat; never move the collectible during observation.
                    var offset=tilted?0f:Mathf.Lerp(opening*.65f,opening*.15f,Mathf.PingPong(frame/120f,1f));
                    session.SetAperturePositionForValidation(new Vector2(center.x+offset,center.z));
                    yield return new WaitForFixedUpdate();
                    maxShift=Mathf.Max(maxShift,Vector3.Distance(start,target.Body.position));
                    maxTilt=Mathf.Max(maxTilt,Quaternion.Angle(rotation,target.Body.rotation));
                    minY=Mathf.Min(minY,target.WorldBounds.min.y);
                    Assert.That(target.ScoreCommitted,Is.False,"Undersized tilted/partial timber scored.");
                    Assert.That(target.WorldBounds.max.y,Is.GreaterThan(.1f),"Rejected timber disappeared under the floor.");
                }
                Debug.Log($"PB DOWNTOWN PARTIAL tilted={tilted}; shift={maxShift}; tilt={maxTilt}; minY={minY}; state={target.State}; score={session.ScoreHalfUnits}");
                if(!tilted) Assert.That(maxShift>.02f || maxTilt>2f,Is.True,"Off-centre partial timber never responded physically.");
                var retreat=target.WorldBounds.center+Vector3.right*5f;
                session.SetAperturePositionForValidation(new Vector2(retreat.x,retreat.z));
                for(var frame=0;frame<180;frame++) yield return new WaitForFixedUpdate();
                Assert.That(target.WorldBounds.min.y,Is.GreaterThan(.08f),"Rejected timber did not recover after retreat.");
                Assert.That(target.State,Is.EqualTo(CaptureLifecycleState.Grounded));
                AssertFinite(target.Body.linearVelocity,"Recovered timber velocity");

            }
            // Reproduce traffic-displaced cargo at the real boundary. Initial fixture
            // placement is synthetic; the observation then uses only the normal motor.
            var edgeCrate=session.CollectibleBodies.Single(b=>b.StableInstanceId=="dx-market-crate-162");
            foreach(var edgeCase in new[]{2,3,0,1})
            {
                var corner=edgeCase==1;
                session.RestartSession();
                foreach(var other in session.CollectibleBodies) if(other!=edgeCrate) other.gameObject.SetActive(false);
                edgeCrate.gameObject.SetActive(true);
                session.SetApertureDiameterForValidation(corner?24f:edgeCase>=2?2.5f:1.9f);
                if(edgeCase>=2)
                {
                    edgeCrate.Body.rotation=Quaternion.Euler(edgeCase==2?90f:45f,0f,0f);
                    edgeCrate.transform.rotation=edgeCrate.Body.rotation;
                }
                var edge=edgeCase>=2?new Vector3(19.21f,.48f,-78.85f):corner?new Vector3(-75.8f,edgeCrate.Body.position.y,-75.8f):new Vector3(-78.86f,edgeCrate.Body.position.y,-9.55f);
                edgeCrate.Body.position=edge;edgeCrate.transform.position=edge;
                Physics.SyncTransforms();
                edge+=Vector3.up*(.12f-edgeCrate.WorldBounds.min.y);
                edgeCrate.Body.position=edge;edgeCrate.transform.position=edge;
                edgeCrate.Body.linearVelocity=Vector3.zero;edgeCrate.Body.angularVelocity=Vector3.zero;
                edgeCrate.Body.WakeUp();Physics.SyncTransforms();
                session.SetAperturePositionForValidation(edgeCase>=2?new Vector2(19.25f,-77.8f):corner?new Vector2(-65f,-65f):new Vector2(-77.8f,-9.55f));
                var edgeProbe=edgeCrate.GetComponent<ReleaseCandidateCollisionProbe>()??edgeCrate.gameObject.AddComponent<ReleaseCandidateCollisionProbe>();
                edgeProbe.TraceBody=edgeCrate.Body;
                var nextEdgeTrace=Time.fixedTime+3f;
                if(corner)
                {
                    session.SetMoveIntentOverride(Vector2.zero);
                    for(var frame=0;frame<300 && !edgeCrate.Body.IsSleeping();frame++) yield return new WaitForFixedUpdate();
                    Assert.That(edgeCrate.Body.IsSleeping(),Is.True,"Corner fixture did not settle before idle observation.");
                    var settled=edgeCrate.Body.position;
                    for(var frame=0;frame<60;frame++) yield return new WaitForFixedUpdate();
                    Assert.That(Vector3.Distance(settled,edgeCrate.Body.position),Is.LessThan(.03f),"Idle input attracted corner cargo.");
                    Assert.That(edgeCrate.State,Is.EqualTo(CaptureLifecycleState.Grounded));
                    Assert.That(session.ScoreHalfUnits,Is.Zero);
                    Debug.Log("PB DOWNTOWN EDGE IDLE: Grounded, unchanged, score0");
                }
                var deadline=Time.fixedTime+25f;var fallingFrames=0;var scoreBefore=session.ScoreHalfUnits;
                var approachStart=edgeCrate.Body.position;
                var checkedApproachGates=false;
                while(!edgeCrate.ScoreCommitted && Time.fixedTime<deadline)
                {
                    var current=edgeCrate.WorldBounds.center;
                    session.SetMoveIntentOverride((new Vector2(current.x,current.z)-new Vector2(session.AperturePosition.x,session.AperturePosition.z))*2f);
                    yield return new WaitForFixedUpdate();
                    Assert.That(session.SignedBoundaryDistanceForValidation,Is.GreaterThanOrEqualTo(session.VisualDiameter*.5f+.06f));
                    if(corner && !checkedApproachGates && edgeCrate.State==CaptureLifecycleState.Grounded &&
                        Vector2.Distance(new Vector2(approachStart.x,approachStart.z),new Vector2(current.x,current.z))>.15f)
                    {
                        checkedApproachGates=true;
                        Assert.That(session.ScoreHalfUnits,Is.Zero,"Outside-opening approach awarded score.");
                        session.SetMoveIntentOverride(Vector2.zero);
                        for(var frame=0;frame<60;frame++) yield return new WaitForFixedUpdate();
                        Assert.That(edgeCrate.Body.linearVelocity.magnitude,Is.LessThan(.15f),"Released approach kept driving cargo.");
                        Assert.That(edgeCrate.State,Is.EqualTo(CaptureLifecycleState.Grounded));
                        var released=edgeCrate.Body.position;
                        session.SetMoveIntentOverride(Vector2.one);
                        for(var frame=0;frame<45;frame++) yield return new WaitForFixedUpdate();
                        Assert.That(Vector3.Distance(released,edgeCrate.Body.position),Is.LessThan(.03f),"Away input attracted cargo.");
                        yield return null;
                        session.Pause();var paused=edgeCrate.Body.position;
                        yield return new WaitForSecondsRealtime(.15f);
                        Assert.That(Vector3.Distance(paused,edgeCrate.Body.position),Is.LessThan(.001f));
                        Assert.That(session.ScoreHalfUnits,Is.Zero);
                        session.Resume();
                        Debug.Log("PB DOWNTOWN EDGE APPROACH: Grounded/score0 before opening; release, away input and pause PASS");
                    }
                    if(Time.fixedTime>=nextEdgeTrace)
                    {
                        nextEdgeTrace=Time.fixedTime+1f;
                        Debug.Log($"PB EDGE TRACE case={edgeCase}; t={Time.fixedTime}; position={edgeCrate.Body.position}; rot={edgeCrate.Body.rotation}; bounds={edgeCrate.WorldBounds}; fullInside={edgeCrate.IsFullyInsideAperture(session.AperturePosition,session.VisibleOpeningDiameter*.5f)}; velocity={edgeCrate.Body.linearVelocity}; force={edgeProbe.AccumulatedForce}; contactTime={edgeProbe.ContactSnapshotTime}; contacts={edgeProbe.ContactSnapshot}");
                    }
                    if(edgeCrate.State==CaptureLifecycleState.Falling) fallingFrames++;
                }
                session.ClearMoveIntentOverride();
                Debug.Log($"PB DOWNTOWN EDGE CAPTURE case={edgeCase}; corner={corner}; start={edge}; body={edgeCrate.Body.position}; hole={session.AperturePosition}; state={edgeCrate.State}; fallingFrames={fallingFrames}; scoreDelta={session.ScoreHalfUnits-scoreBefore}");
                Assert.That(edgeCrate.ScoreCommitted,Is.True,"A fitting edge crate remained unreachable through the normal motor.");
                Assert.That(fallingFrames,Is.GreaterThanOrEqualTo(3));
                Assert.That(session.ScoreHalfUnits-scoreBefore,Is.EqualTo(edgeCrate.ValueHalfUnits));
                Assert.That(session.SignedBoundaryDistanceForValidation,Is.GreaterThanOrEqualTo(session.VisualDiameter*.5f+.075f));
                if(corner) Assert.That(checkedApproachGates,Is.True,"Corner fixture never observed outside-opening physical approach.");
            }
            session.RestartSession();
            Assert.That(session.ScoreHalfUnits,Is.Zero);
            Assert.That(edgeCrate.ScoreCommitted,Is.False);
            Assert.That(Vector3.Distance(edgeCrate.Body.position,edgeCrate.SpawnPosition),Is.LessThan(.001f));
            var person=session.LivingTrafficCoordinator.Agents.Where(a=>a.Role==LivingTrafficRole.Person)
                .OrderBy(a=>a.CollectibleBody.RequiredCaptureDiameter).First();
            var privateFields=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var vertices=(Vector2[])typeof(PolarityArenaSession).GetField("boundaryVertices",privateFields).GetValue(session);
            var fixtureBoundary=new ConvexArenaBoundary(vertices.Select(v=>new Float2(v.x,v.y)));
            var feedbackField=typeof(PolarityArenaSession).GetField("boundaryFeedbackUntil",privateFields);
            var intentField=typeof(PolarityArenaSession).GetField("moveIntent",privateFields);
            foreach(var kind in new[]{"anchored-mode","living-motor-disabled","declared-oversize","interior"})
            {
                session.RestartSession();
                var denied=kind=="living-motor-disabled"?person.CollectibleBody:edgeCrate;
                var mobility=denied.Mobility;var requiredOverride=denied.RequiredCaptureDiameterOverride;
                var spawn=denied.SpawnPosition;var rotation=denied.SpawnRotation;var motorEnabled=person.enabled;
                foreach(var other in session.CollectibleBodies) if(other!=denied) other.gameObject.SetActive(false);
                denied.gameObject.SetActive(true);
                if(kind=="anchored-mode") denied.ConfigureGroundedMobility(GroundedMobility.AnchoredWhileGrounded);
                // A declared-size fixture isolates the eligibility gate from collider fit;
                // real undersized geometries are covered by the complete family bands.
                if(kind=="declared-oversize") denied.Configure(denied.StableInstanceId,denied.CapturePolicy,denied.Body,denied.Collectible,100f);
                if(kind=="living-motor-disabled")
                {
                    person.enabled=false;
                    Assert.That(session.LivingTrafficCoordinator.TryGetAgent(denied,out _),Is.True);
                }
                try
                {
                    session.SetApertureDiameterForValidation(24f);
                    var location=kind=="interior"?new Vector3(-57.5f,denied.Body.position.y,-57.5f):new Vector3(-75.8f,denied.Body.position.y,-75.8f);
                    denied.Body.position=location;denied.transform.position=location;Physics.SyncTransforms();
                    location+=Vector3.up*(.12f-denied.WorldBounds.min.y);
                    denied.Body.position=location;denied.transform.position=location;Physics.SyncTransforms();
                    session.SetAperturePositionForValidation(new Vector2(-67.115f,-67.115f));
                    session.SetMoveIntentOverride(Vector2.zero);
                    for(var frame=0;frame<300 && !denied.Body.isKinematic && !denied.Body.IsSleeping();frame++) yield return new WaitForFixedUpdate();
                    Assert.That(denied.Body.isKinematic || denied.Body.IsSleeping(),Is.True,"Negative fixture did not settle: "+kind);
                    Assert.That(denied.Body.isKinematic,Is.False,"Kinematic fallback masked exclusion gate: "+kind);
                    Assert.That(denied.IsAnchoredWhileGrounded,Is.EqualTo(kind=="anchored-mode"));
                    Assert.That(denied.IsCaptureEligible(session.VisibleOpeningDiameter),Is.EqualTo(kind!="declared-oversize"));
                    Assert.That(denied.IsFullyInsideAperture(new Vector3(denied.Body.position.x,session.AperturePosition.y,denied.Body.position.z),session.VisibleOpeningDiameter*.5f),Is.True);
                    var centre=denied.WorldBounds.center;
                    var clearance=fixtureBoundary.SignedDistance(new Float2(centre.x,centre.z));
                    Assert.That(clearance,Is.GreaterThanOrEqualTo(0f));
                    Assert.That(clearance>=session.VisualDiameter*.5f+.08f,Is.EqualTo(kind=="interior"));
                    Assert.That(session.LivingTrafficCoordinator.TryGetAgent(denied,out _),Is.EqualTo(kind=="living-motor-disabled"));
                    var settled=denied.Body.position;
                    for(var frame=0;frame<60;frame++)
                    {
                        session.SetMoveIntentOverride(-Vector2.one);
                        var beforeMotor=session.AperturePosition;
                        yield return new WaitForFixedUpdate();
                        if(frame>20)
                        {
                            Assert.That(Vector2.Dot(((Vector2)intentField.GetValue(session)).normalized,(-Vector2.one).normalized),Is.GreaterThan(.999f));
                            Assert.That((float)feedbackField.GetValue(session),Is.GreaterThan(Time.unscaledTime),"Fixture motor did not touch boundary.");
                            Assert.That(Vector3.Distance(beforeMotor,session.AperturePosition),Is.LessThan(.005f),"Fixture motor did not stop at boundary.");
                            Assert.That(session.SignedBoundaryDistanceForValidation,Is.GreaterThanOrEqualTo(session.VisualDiameter*.5f+.06f));
                        }
                    }
                    Assert.That(Vector3.Distance(settled,denied.Body.position),Is.LessThan(.03f),"Boundary approach attracted excluded fixture: "+kind);
                    Assert.That(denied.State,Is.EqualTo(CaptureLifecycleState.Grounded));
                    Assert.That(session.ScoreHalfUnits,Is.Zero);
                    Debug.Log($"PB DOWNTOWN EDGE DENIED {kind}: displacement={Vector3.Distance(settled,denied.Body.position)}; Grounded; score0");
                }
                finally
                {
                    session.ClearMoveIntentOverride();person.enabled=motorEnabled;
                    denied.ConfigureGroundedMobility(mobility);
                    denied.Body.position=spawn;denied.transform.position=spawn;denied.Body.rotation=rotation;denied.transform.rotation=rotation;
                    denied.Configure(denied.StableInstanceId,denied.CapturePolicy,denied.Body,denied.Collectible,requiredOverride);
                    session.RestartSession();
                }
            }
            // Controlled support fixture for the previously observed stalled-Falling
            // branch. It uses the same crate/pickup pair as the natural failure, but
            // roof support is a deliberate approximation, not a replay of that side contact.
            // Initial lifecycle/poses and the fixed support are synthetic. After setup,
            // only the shared ordinary-input driver acts; the crate has no scripted force.
            session.RestartSession();
            var stalledCrate=session.CollectibleBodies.Single(b=>b.StableInstanceId=="dx-market-crate-142");
            var supportAgent=session.LivingTrafficCoordinator.Agents.Single(a=>a.StableInstanceId=="dapa-city-129-81c050d9");
            var supportBody=supportAgent.CollectibleBody;
            var supportEnabled=supportAgent.enabled;
            var supportConstraints=supportAgent.Body.constraints;
            var authoredConstraintsField=typeof(RuntimeCollectibleBody).GetField("authoredConstraints",privateFields);
            var authoredSupportConstraints=(RigidbodyConstraints)authoredConstraintsField.GetValue(supportBody);
            var scoreEvents=0;
            void ObserveStalledScore(RuntimeCollectibleBody body,int value)
            {
                if(body==stalledCrate) scoreEvents++;
            }
            session.ScoreCommitted+=ObserveStalledScore;
            try
            {
                foreach(var other in session.CollectibleBodies)
                    if(other!=stalledCrate && other!=supportBody) other.gameObject.SetActive(false);
                supportAgent.enabled=false;
                authoredConstraintsField.SetValue(supportBody,RigidbodyConstraints.FreezeAll);
                supportAgent.Body.constraints=RigidbodyConstraints.FreezeAll;
                supportAgent.transform.SetPositionAndRotation(new Vector3(0f,.12f,0f),supportBody.SpawnRotation);
                supportAgent.Body.position=supportAgent.transform.position;
                supportAgent.Body.rotation=supportAgent.transform.rotation;
                supportAgent.Body.linearVelocity=Vector3.zero;
                supportAgent.Body.angularVelocity=Vector3.zero;
                stalledCrate.Body.rotation=Quaternion.identity;stalledCrate.transform.rotation=Quaternion.identity;
                Physics.SyncTransforms();
                var supportBounds=supportBody.WorldBounds;
                var crateBounds=stalledCrate.WorldBounds;
                var initial=stalledCrate.Body.position+new Vector3(
                    supportBounds.center.x-crateBounds.center.x,
                    supportBounds.max.y+.01f-crateBounds.min.y,
                    supportBounds.center.z-crateBounds.center.z);
                stalledCrate.Body.position=initial;stalledCrate.transform.position=initial;
                stalledCrate.Body.linearVelocity=Vector3.zero;stalledCrate.Body.angularVelocity=Vector3.zero;
                session.SetApertureDiameterForValidation(2.5f);
                session.SetAperturePositionForValidation(new Vector2(supportBounds.center.x,supportBounds.center.z));
                session.SetMoveIntentOverride(Vector2.zero);
                // Let the session perform the real initial transition and register
                // lifecycle ownership before assigning the labelled fixture state.
                stalledCrate.Body.WakeUp();Physics.SyncTransforms();
                // The normal spatial-index refresh runs at 4 Hz after a fixture relocation.
                for(var frame=0;frame<90 && stalledCrate.State==CaptureLifecycleState.Grounded;frame++)
                    yield return new WaitForFixedUpdate();
                Assert.That(stalledCrate.State,Is.EqualTo(CaptureLifecycleState.RimContact));
                stalledCrate.TransitionTo(CaptureLifecycleState.Falling,Time.fixedTime);
                stalledCrate.Body.WakeUp();Physics.SyncTransforms();
                var probe=stalledCrate.GetComponent<ReleaseCandidateCollisionProbe>()??stalledCrate.gameObject.AddComponent<ReleaseCandidateCollisionProbe>();
                probe.TraceBody=stalledCrate.Body;
                Assert.That(stalledCrate.Body.isKinematic,Is.False);
                Assert.That(stalledCrate.Body.constraints,Is.EqualTo(RigidbodyConstraints.None));
                Assert.That(session.VisibleOpeningDiameter,Is.EqualTo(2.107143f).Within(.00001f));
                Assert.That(stalledCrate.IsCaptureEligible(session.VisibleOpeningDiameter),Is.True);
                Assert.That(supportBody.IsCaptureEligible(session.VisibleOpeningDiameter),Is.False);
                var deadline=Time.fixedTime+45f;
                var setupDeadline=Time.fixedTime+6f;
                var stalledSeconds=0f;
                while(stalledSeconds<2f && Time.fixedTime<setupDeadline)
                {
                    yield return new WaitForFixedUpdate();
                    var supported=probe.ContactSnapshotTime>=Time.fixedTime-Time.fixedDeltaTime*1.5f &&
                        probe.UpwardSupportContactCount>0 && probe.ContactSnapshot.Contains(supportAgent.name);
                    var stationary=stalledCrate.Body.linearVelocity.magnitude<.15f && stalledCrate.Body.angularVelocity.magnitude<.2f;
                    stalledSeconds=supported && stationary && stalledCrate.State==CaptureLifecycleState.Falling
                        ?stalledSeconds+Time.fixedDeltaTime:0f;
                    Assert.That(stalledCrate.ScoreCommitted,Is.False,"Controlled support fixture scored before recovery.");
                }
                Assert.That(stalledSeconds,Is.GreaterThanOrEqualTo(2f),"Fixture failed to establish actual stationary Falling on physical roof contacts.");
                Assert.That(session.ScoreHalfUnits,Is.Zero);
                var lifecycleBodies=(HashSet<RuntimeCollectibleBody>)typeof(PolarityArenaSession).GetField("activeLifecycleBodies",privateFields).GetValue(session);
                var confirmedBodies=(HashSet<RuntimeCollectibleBody>)typeof(PolarityArenaSession).GetField("apertureFitConfirmedBodies",privateFields).GetValue(session);
                Assert.That(lifecycleBodies.Contains(stalledCrate),Is.True,"Fixture bypassed session lifecycle ownership.");
                Assert.That(confirmedBodies.Contains(stalledCrate),Is.True,"Fixture bypassed actual centered-fit registration.");
                Debug.Log($"PB STALLED FALLING FIXTURE established: opening={session.VisibleOpeningDiameter}; state={stalledCrate.State}; position={stalledCrate.Body.position}; bounds={stalledCrate.WorldBounds}; velocity={stalledCrate.Body.linearVelocity}; angular={stalledCrate.Body.angularVelocity}; contactTime={probe.ContactSnapshotTime}; contacts={probe.ContactSnapshot}");
                var driver=new ProductionCapturePathPlayModeTests.DowntownOrdinaryInputDriver();
                var fallingFrames=0;var downwardFrames=0;var resumedDownwardForceFrames=0;var previousBottom=stalledCrate.WorldBounds.min.y;
                var nextTrace=Time.fixedTime+1f;
                while(!stalledCrate.ScoreCommitted && Time.fixedTime<deadline)
                {
                    driver.Tick(session,stalledCrate,probe);
                    yield return new WaitForFixedUpdate();
                    if(stalledCrate.State==CaptureLifecycleState.Falling)
                    {
                        fallingFrames++;
                        if(probe.VelocityBeforePhysics.y<-.2f && probe.AccumulatedForce.y<-stalledCrate.Body.mass*11f)
                            resumedDownwardForceFrames++;
                        Assert.That(new Vector2(probe.AccumulatedForce.x,probe.AccumulatedForce.z).magnitude,
                            Is.LessThanOrEqualTo(stalledCrate.Body.mass*18f+.001f),"Supported recovery exceeded its horizontal force budget.");
                        if(stalledCrate.Body.linearVelocity.y<-.05f && stalledCrate.WorldBounds.min.y<previousBottom-.0001f)
                            downwardFrames++;
                    }
                    previousBottom=stalledCrate.WorldBounds.min.y;
                    if(Time.fixedTime>=nextTrace)
                    {
                        nextTrace=Time.fixedTime+1f;
                        Debug.Log($"PB STALLED FALLING FIXTURE trace: state={stalledCrate.State}; position={stalledCrate.Body.position}; velocity={stalledCrate.Body.linearVelocity}; force={probe.AccumulatedForce}; contactTime={probe.ContactSnapshotTime}; contacts={probe.ContactSnapshot}");
                    }
                    Assert.That(supportBody.ScoreCommitted,Is.False);
                }
                Debug.Log($"PB STALLED FALLING FIXTURE result: state={stalledCrate.State}; recoveries={driver.RecoveryCount}; fallingRecoveries={driver.FallingRecoveryCount}; fallingFrames={fallingFrames}; downwardFrames={downwardFrames}; resumedDownwardForceFrames={resumedDownwardForceFrames}; scoreEvents={scoreEvents}; score={session.ScoreHalfUnits}");
                Assert.That(driver.FallingRecoveryCount,Is.GreaterThanOrEqualTo(1));
                Assert.That(stalledCrate.ScoreCommitted,Is.True);
                Assert.That(fallingFrames,Is.GreaterThanOrEqualTo(3));
                Assert.That(downwardFrames,Is.GreaterThanOrEqualTo(3),"Stationary Falling frames cannot prove physical descent.");
                Assert.That(resumedDownwardForceFrames,Is.GreaterThanOrEqualTo(3),"Ordinary downward capture pressure did not resume during actual descent.");
                Assert.That(stalledCrate.WorldBounds.max.y,Is.LessThan(.12f));
                Assert.That(scoreEvents,Is.EqualTo(1));
                Assert.That(session.ScoreHalfUnits,Is.EqualTo(stalledCrate.ValueHalfUnits));
            }
            finally
            {
                session.ClearMoveIntentOverride();session.ScoreCommitted-=ObserveStalledScore;
                authoredConstraintsField.SetValue(supportBody,authoredSupportConstraints);
                supportAgent.enabled=supportEnabled;supportAgent.Body.constraints=supportConstraints;
                session.RestartSession();
            }
        }

        [UnityTest,Timeout(120000)]
        public IEnumerator DowntownTrafficMovesLoosePropsButKeepsHouseAnchored()
        {
            yield return LoadDowntownRuntime();
            var session=DowntownBindings().session;
            var car=session.LivingTrafficCoordinator.Agents.Where(a=>a.Role==PolarityBrawl.Runtime.LivingTraffic.LivingTrafficRole.Vehicle).OrderBy(a=>a.CollectibleBody.RequiredCaptureDiameter).First();
            var targets=new[]{
                session.CollectibleBodies.First(b=>b.Collectible.definition.stableId=="dx-def-SingleCrate"),
                session.CollectibleBodies.First(b=>b.Collectible.definition.stableId=="dx-def-SingleTimber"),
                session.CollectibleBodies.First(b=>b.Collectible.definition.stableId=="dx-def-SingleRock"),
                session.CollectibleBodies.First(b=>b.Collectible.definition.semanticRole=="vegetation" && b.WorldBounds.size.y>3f && b.WorldBounds.size.y<6f),
                session.CollectibleBodies.First(b=>b.IsAnchoredWhileGrounded)};
            var contactCases=targets.SelectMany((target,index)=>(index==0?new[]{1f,3f,car.Profile.FleeSpeed}:new[]{car.Profile.FleeSpeed})
                .Select(speed=>(target,speed))).ToArray();
            foreach(var contactCase in contactCases)
            {
                var target=contactCase.target;
                session.RestartSession();
                foreach(var other in session.CollectibleBodies) if(other!=target && other!=car.CollectibleBody) other.gameObject.SetActive(false);
                var forward=car.MotionRig.WorldPlanarForward(car.Body.rotation);
                var rotation=Quaternion.FromToRotation(forward,Vector3.forward)*car.Body.rotation;
                car.transform.SetPositionAndRotation(new Vector3(0f,.12f,2f),rotation);car.Body.position=car.transform.position;car.Body.rotation=rotation;
                Physics.SyncTransforms();
                var cb=car.CollectibleBody.WorldBounds;var tb=target.WorldBounds;
                var delta=new Vector3(cb.center.x-tb.center.x,.12f-tb.min.y,cb.max.z+.04f-tb.min.z);
                target.transform.position+=delta;target.Body.position=target.transform.position;
                // Controlled initial moving-car state; target receives no scripted force or velocity.
                car.Body.linearVelocity=Vector3.forward*contactCase.speed;
                car.Body.WakeUp();target.Body.WakeUp();Physics.SyncTransforms();
                var before=target.Body.position;var beforeRotation=target.Body.rotation;
                var startAt=Time.fixedTime;var maxShift=0f;var carTravel=0f;var startCar=car.Body.position;
                session.SetAperturePositionForValidation(new Vector2(0f,cb.min.z-.75f));
                for(var frame=0;frame<360;frame++)
                {
                    yield return new WaitForFixedUpdate();
                    maxShift=Mathf.Max(maxShift,Vector3.Distance(before,target.Body.position));
                    carTravel=Mathf.Max(carTravel,Vector3.Distance(startCar,car.Body.position));
                    AssertFinite(target.Body.position,"traffic target");AssertFinite(car.Body.position,"traffic car");
                }
                var contact=car.LastNudgeAt>=startAt && car.LastNudgePartner==target.Body.GetInstanceID();
                Debug.Log($"PB DOWNTOWN TRAFFIC target={target.StableInstanceId}; initialCarSpeed={contactCase.speed}; anchored={target.IsAnchoredWhileGrounded}; moved={maxShift}; carTravel={carTravel}; nudge={car.LastNudgeImpulse}; partner={car.LastNudgePartner}; targetId={target.Body.GetInstanceID()}; contact={contact}");
                if(target.IsAnchoredWhileGrounded) Assert.That(maxShift,Is.LessThan(.005f));
                else
                {
                    Assert.That(contact,Is.True,"No observed physical nudge partner "+target.StableInstanceId);
                    Assert.That(maxShift,Is.GreaterThan(.03f),"Moving car did not displace "+target.StableInstanceId);
                    Assert.That(car.LastNudgeImpulse,Is.InRange(.0001f,1.25f));
                }
                Assert.That(target.ScoreCommitted,Is.False);
                // Remove only the impact source; the prop keeps its actual pose,
                // velocity, gravity and contacts, with no artificial settling force.
                car.gameObject.SetActive(false);
                for(var frame=0;frame<120;frame++) yield return new WaitForFixedUpdate();
                for(var window=0;window<2;window++)
                {
                    var position=target.Body.position;var orientation=target.Body.rotation;
                    var drift=0f;var turn=0f;
                    for(var frame=0;frame<120;frame++)
                    {
                        yield return new WaitForFixedUpdate();
                        drift=Mathf.Max(drift,Vector3.Distance(position,target.Body.position));
                        turn=Mathf.Max(turn,Quaternion.Angle(orientation,target.Body.rotation));
                    }
                    Debug.Log($"PB DOWNTOWN SETTLE target={target.StableInstanceId}; initialCarSpeed={contactCase.speed}; window={window}; drift={drift}; turnDegrees={turn}; speed={target.Body.linearVelocity.magnitude}; spin={target.Body.angularVelocity.magnitude}");
                    Assert.That(drift,Is.LessThan(.03f));Assert.That(turn,Is.LessThan(2f));
                    Assert.That(target.Body.linearVelocity.magnitude,Is.LessThan(.1f));
                    Assert.That(target.Body.angularVelocity.magnitude,Is.LessThan(.1f));
                    Assert.That(target.ScoreCommitted,Is.False);
                }
            }
        }

        [UnityTest,Timeout(120000)]
        public IEnumerator DowntownForwardContactStartsAtRestAndKeepsStrictObstacles()
        {
            yield return LoadDowntownRuntime();
            var session=DowntownBindings().session;
            var coordinator=session.LivingTrafficCoordinator;
            var targets=new[]{session.CollectibleBodies.First(b=>b.Collectible.definition.stableId=="dx-def-SingleCrate"),
                session.CollectibleBodies.First(b=>b.name.IndexOf("traffic-cone",StringComparison.OrdinalIgnoreCase)>=0)};
            var car=coordinator.Agents.Where(a=>a.Role==LivingTrafficRole.Vehicle && a.Body.mass>=targets.Max(t=>t.Body.mass)/.3f)
                .OrderBy(a=>a.CollectibleBody.RequiredCaptureDiameter).First();
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var classify=typeof(LivingTrafficCoordinator).GetMethod("IsBlockingCollider",flags);
            foreach(var target in targets)
            {
                session.RestartSession();
                foreach(var other in session.CollectibleBodies) if(other!=target && other!=car.CollectibleBody) other.gameObject.SetActive(false);
                var rotation=Quaternion.FromToRotation(car.MotionRig.WorldPlanarForward(car.Body.rotation),Vector3.forward)*car.Body.rotation;
                car.transform.SetPositionAndRotation(new Vector3(0f,.12f,2f),rotation);car.Body.position=car.transform.position;car.Body.rotation=rotation;
                Physics.SyncTransforms();
                var cb=car.CollectibleBody.WorldBounds;var tb=target.WorldBounds;
                target.transform.position+=new Vector3(cb.center.x-tb.center.x,.12f-tb.min.y,cb.max.z+.25f-tb.min.z);
                target.Body.position=target.transform.position;car.Body.linearVelocity=Vector3.zero;car.Body.angularVelocity=Vector3.zero;
                Physics.SyncTransforms();
                var solid=target.GetComponentsInChildren<Collider>().First(c=>c.enabled && !c.isTrigger && c.attachedRigidbody==target.Body);
                bool Blocks(bool strict)=>(bool)classify.Invoke(coordinator,new object[]{solid,car,.13f,Vector3.forward,strict,false});
                Assert.That(Blocks(false),Is.False,target.StableInstanceId+" forward admission");
                Assert.That(Blocks(true),Is.True,target.StableInstanceId+" strict physical volume");
                var mass=target.Body.mass;
                target.Body.mass=car.Body.mass*.31f;Assert.That(Blocks(false),Is.True,"heavy object");target.Body.mass=mass;
                var constraints=target.Body.constraints;
                target.Body.constraints|=RigidbodyConstraints.FreezePositionX;Assert.That(Blocks(false),Is.True,"position lock");target.Body.constraints=constraints;
                var scale=target.transform.localScale;
                target.transform.localScale=scale*3f;Physics.SyncTransforms();Assert.That(Blocks(false),Is.True,"oversized union");
                // A tiny queried child must not bypass the large solid collider on this same body.
                var tinyQuery=target.gameObject.AddComponent<BoxCollider>();tinyQuery.size=Vector3.one*.03f;
                Physics.SyncTransforms();
                Assert.That((bool)classify.Invoke(coordinator,new object[]{tinyQuery,car,.13f,Vector3.forward,false,false}),Is.True,"small child cannot bypass the full physical union");
                UnityEngine.Object.DestroyImmediate(tinyQuery);
                target.transform.localScale=scale;Physics.SyncTransforms();
                var targetFront=target.Body.position;
                target.Body.position=targetFront-Vector3.forward*(cb.size.z+target.WorldBounds.size.z+.5f);
                Physics.SyncTransforms();
                var footprint=typeof(LivingTrafficCoordinator).GetMethod("ReadFootprint",flags).Invoke(coordinator,new object[]{car.CoordinatorOrder});
                var boundary=(ConvexArenaBoundary)typeof(PolarityArenaSession).GetField("boundary",flags).GetValue(session);
                var reverseProbe=typeof(LivingTrafficCoordinator).GetMethod("ProbeVehicleReverseClearance",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
                var reverseArgs=new object[]{car,footprint,Vector3.forward,2.3f,0f,boundary,new Collider[64],new RaycastHit[64],null,null,null,0};
                Assert.That((float)reverseProbe.Invoke(null,reverseArgs),Is.LessThan(2.3f),"rear probe must still block this crate/cone");
                target.Body.position=targetFront;Physics.SyncTransforms();
                var score=session.ScoreHalfUnits;var before=target.Body.position;var carBefore=car.Body.position;
                var contactAt=-1f;var carAtContact=carBefore;var maxShift=0f;var beforeContactSpeed=0f;var fleeing=false;
                session.SetAperturePositionForValidation(new Vector2(0f,cb.min.z-.75f));
                car.Body.WakeUp();target.Body.WakeUp();
                for(var frame=0;frame<480;frame++)
                {
                    yield return new WaitForFixedUpdate();
                    maxShift=Mathf.Max(maxShift,Vector3.Distance(before,target.Body.position));
                    fleeing|=(float)typeof(LivingTrafficAgent).GetField("fleeMemoryUntil",flags).GetValue(car)>=Time.fixedTime;
                    if(contactAt<0f)
                    {
                        beforeContactSpeed=Mathf.Max(beforeContactSpeed,car.Body.linearVelocity.magnitude);
                        if(car.LastNudgePartner==target.Body.GetInstanceID() && car.LastNudgeAt>=Time.fixedTime-1f)
                        {contactAt=Time.fixedTime;carAtContact=car.Body.position;}
                    }
                }
                var continuation=Vector3.Dot(car.Body.position-carAtContact,Vector3.forward);
                Debug.Log($"PB DOWNTOWN FORWARD REST target={target.StableInstanceId}; contactAt={contactAt}; beforeContactSpeed={beforeContactSpeed}; fleeing={fleeing}; shift={maxShift}; continuation={continuation}; impulse={car.LastNudgeImpulse}; scoreDelta={session.ScoreHalfUnits-score}");
                Assert.That(contactAt,Is.GreaterThan(0f));Assert.That(beforeContactSpeed,Is.GreaterThan(.3f));
                Assert.That(fleeing,Is.True);Assert.That(maxShift,Is.GreaterThan(.03f));Assert.That(continuation,Is.GreaterThan(.3f));
                Assert.That(car.LastNudgeImpulse,Is.InRange(.0001f,1.25f));Assert.That(session.ScoreHalfUnits,Is.EqualTo(score));
            }
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator DowntownBlockedRearUsesClearForwardPrefixWithoutCompleteExit()
        {
            yield return LoadDowntownRuntime();
            var session = DowntownBindings().session;
            var coordinator = session.LivingTrafficCoordinator;
            var car = coordinator.Agents.First(a => a.name == "DAPA_VEN_126_vehicle-container-color02");
            foreach (var other in session.CollectibleBodies)
                if (other != car.CollectibleBody) other.gameObject.SetActive(false);
            var rotation = Quaternion.AngleAxis(Vector3.SignedAngle(car.MotionRig.WorldPlanarForward(car.Body.rotation), Vector3.forward, Vector3.up), Vector3.up) * car.Body.rotation;
            car.transform.SetPositionAndRotation(new Vector3(0f, .12f, 2f), rotation);
            car.Body.position = car.transform.position;
            car.Body.rotation = rotation;
            car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
            session.SetAperturePositionForValidation(new Vector2(-50f, -50f));
            Physics.SyncTransforms();
            var bounds = car.CollectibleBody.WorldBounds;
            var rear = new GameObject("Traffic prefix test rear wall");
            var front = new GameObject("Traffic prefix test distant front wall");
            rear.transform.position = new Vector3(bounds.center.x, bounds.center.y, bounds.min.z - .32f);
            rear.AddComponent<BoxCollider>().size = new Vector3(100f, 5f, .4f);
            front.transform.position = new Vector3(bounds.center.x, bounds.center.y, bounds.max.z + 2.2f);
            front.AddComponent<BoxCollider>().size = new Vector3(100f, 5f, .4f);
            Physics.SyncTransforms();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var footprint = typeof(LivingTrafficCoordinator).GetMethod("ReadFootprint", flags).Invoke(coordinator, new object[] { car.CoordinatorOrder });
            var boundary = typeof(PolarityArenaSession).GetField("boundary", flags).GetValue(session);
            var distance = (float)typeof(LivingTrafficCoordinator).GetMethod("VehicleCoursePlanningDistance", flags | System.Reflection.BindingFlags.Static)
                .Invoke(null, new object[] { car, footprint, Vector3.right, car.Profile.ObstacleLookahead });
            var probeArgs = new object[] { car, footprint, Vector3.forward, Vector3.right, distance, boundary, null, null, Vector3.zero };
            var clearance = (float)typeof(LivingTrafficCoordinator).GetMethod("ProbeVehicleManeuverArc", flags).Invoke(coordinator, probeArgs);
            Assert.That(clearance, Is.InRange(.6f, distance - .01f), "Fixture needs a clear prefix but blocked full future turn. Blocker=" + probeArgs[7] + "; bounds=" + bounds);
            for (var sign = -1; sign <= 1; sign++)
                Assert.That((float)typeof(LivingTrafficAgent).GetMethod("MeasureRearPath", flags)
                    .Invoke(car, new object[] { .12f, sign, null, Vector3.zero, 0 }), Is.LessThan(.119f), "Fixture rear must be blocked.");
            typeof(LivingTrafficAgent).GetField("targetPlanarVelocity", flags).SetValue(car, Vector3.zero);
            var states = (Array)typeof(LivingTrafficCoordinator).GetField("physicalVehicleEscapes", flags).GetValue(coordinator);
            var escape = states.GetValue(car.CoordinatorOrder);
            escape.GetType().GetField("Active").SetValue(escape, true);
            escape.GetType().GetField("Heading").SetValue(escape, Vector3.right);
            escape.GetType().GetField("OriginalHeading").SetValue(escape, Vector3.forward);
            escape.GetType().GetField("Origin").SetValue(escape, car.Body.position);
            escape.GetType().GetField("NextProbeAt").SetValue(escape, 0f);
            states.SetValue(escape, car.CoordinatorOrder);
            var start = car.Body.position;
            var maxTravel = 0f;
            var driving = false;
            try
            {
                for (var step = 0; step < 180; step++)
                {
                    yield return new WaitForFixedUpdate();
                    driving |= (float)typeof(LivingTrafficAgent).GetProperty("CommandedSpeed", flags).GetValue(car) > .5f;
                    maxTravel = Mathf.Max(maxTravel, Vector3.Distance(start, car.Body.position));
                }
                Assert.That(driving, Is.True, "A distant obstruction must not suppress locally clear forward intent when the rear is blocked.");
                Assert.That(maxTravel, Is.GreaterThan(.3f), "The physical vehicle must use the available forward space.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rear);
                UnityEngine.Object.DestroyImmediate(front);
            }
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator DowntownCarReversesOutOfThreeSidedPocketAndRetriesReopenedRear()
        {
            yield return LoadDowntownRuntime();
            var session = DowntownBindings().session;
            var car = session.LivingTrafficCoordinator.Agents
                .Where(a => a.Role == LivingTrafficRole.Vehicle)
                .OrderBy(a => a.CollectibleBody.RequiredCaptureDiameter).First();
            foreach (var initiallyClosed in new[] { false, true })
            {
                session.RestartSession();
                foreach (var other in session.CollectibleBodies)
                    if (other != car.CollectibleBody) other.gameObject.SetActive(false);
                var rotation = Quaternion.FromToRotation(car.MotionRig.WorldPlanarForward(car.Body.rotation), Vector3.forward) * car.Body.rotation;
                car.transform.SetPositionAndRotation(new Vector3(0f, .12f, 2f), rotation);
                car.Body.position = car.transform.position;
                car.Body.rotation = rotation;
                car.Body.linearVelocity = car.Body.angularVelocity = Vector3.zero;
                session.SetAperturePositionForValidation(new Vector2(-50f, -50f));
                Physics.SyncTransforms();
                var bounds = car.CollectibleBody.WorldBounds;
                var walls = new List<GameObject>();
                GameObject Wall(string name, Vector3 centre, Vector3 size)
                {
                    var wall = new GameObject("Traffic pocket test " + name);
                    wall.transform.position = centre;
                    wall.AddComponent<BoxCollider>().size = size;
                    walls.Add(wall);
                    return wall;
                }
                const float thickness = .4f;
                const float gap = .10f;
                var rearExit = bounds.min.z - 3f;
                var front = bounds.max.z + gap;
                var halfWidth = bounds.extents.x + gap;
                Wall("front", new Vector3(bounds.center.x, bounds.center.y, front + thickness * .5f),
                    new Vector3(halfWidth * 2f + thickness * 2f, 3f, thickness));
                foreach (var sign in new[] { -1f, 1f })
                    Wall("side", new Vector3(bounds.center.x + sign * (halfWidth + thickness * .5f),
                            bounds.center.y, (front + rearExit) * .5f),
                        new Vector3(thickness, 3f, front - rearExit));
                var rearWall = initiallyClosed
                    ? Wall("rear", new Vector3(bounds.center.x, bounds.center.y, bounds.min.z - gap - thickness * .5f),
                        new Vector3(halfWidth * 2f + thickness * 2f, 3f, thickness)) : null;
                Physics.SyncTransforms();
                car.Body.WakeUp();
                var start = car.Body.position;
                var minimumZ = start.z;
                var reversed = false;
                var escaped = false;
                var trace = new List<string> { "seconds,x,z,vx,vz,eligible,escape,stuck,cooldown,reverseUntil" };
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var started = Time.fixedTime;
                var escapeStates = typeof(LivingTrafficCoordinator).GetField("physicalVehicleEscapes", flags);
                float AgentValue(string name) => (float)typeof(LivingTrafficAgent).GetField(name, flags).GetValue(car);
                try
                {
                    for (var step = 0; step < 3600; step++)
                    {
                        if (step == 180)
                        {
                            yield return null;
                            session.Pause();
                            var pausedPosition = car.Body.position;
                            for (var frame = 0; frame < 5; frame++) yield return null;
                            Assert.That(Vector3.Distance(pausedPosition, car.Body.position), Is.LessThan(.001f));
                            session.Resume();
                        }
                        if (initiallyClosed && step == 360)
                        {
                            Assert.That(start.z - minimumZ, Is.LessThan(.25f), "Closed rear was penetrated.");
                            car.ResetRuntimeState();
                            var resetEscape = ((Array)escapeStates.GetValue(session.LivingTrafficCoordinator)).GetValue(car.CoordinatorOrder);
                            Assert.That((bool)resetEscape.GetType().GetField("Active").GetValue(resetEscape), Is.False,
                                "Motor reset retained the previous pocket escape.");
                            UnityEngine.Object.DestroyImmediate(rearWall);
                            Physics.SyncTransforms();
                        }
                        yield return new WaitForFixedUpdate();
                        var position = car.Body.position;
                        if (step % 30 == 0)
                        {
                            var escape = ((Array)escapeStates.GetValue(session.LivingTrafficCoordinator)).GetValue(car.CoordinatorOrder);
                            var active = (bool)escape.GetType().GetField("Active").GetValue(escape);
                            var v = car.Body.linearVelocity;
                            trace.Add(FormattableString.Invariant($"{Time.fixedTime-started:F3},{position.x:F4},{position.z:F4},{v.x:F4},{v.z:F4},{car.IsMotorEligible},{active},{AgentValue("stuckDemandSeconds"):F3},{AgentValue("recoveryCooldownUntil")-Time.fixedTime:F3},{AgentValue("recoveryEndsAt")-Time.fixedTime:F3}"));
                        }
                        AssertFinite(position, "pocket car");
                        minimumZ = Mathf.Min(minimumZ, position.z);
                        reversed |= position.z < start.z - .25f &&
                            Vector3.Dot(car.Body.linearVelocity, Vector3.forward) < -.15f;
                        // The full body must get outside a side wall after backing
                        // through the mouth; a small rearward oscillation cannot pass.
                        var actual = car.CollectibleBody.WorldBounds;
                        if (minimumZ < rearExit && position.z < front &&
                            (actual.min.x > bounds.center.x + halfWidth + thickness ||
                             actual.max.x < bounds.center.x - halfWidth - thickness))
                        { escaped = true; break; }
                    }
                    Debug.Log($"PB PHYSICAL POCKET closed={initiallyClosed}; reversed={reversed}; escaped={escaped}; minimumZ={minimumZ}; final={car.Body.position}; rearExit={rearExit}; bounds={bounds}; elapsed={Time.fixedTime-started}");
                    var rearProbe = typeof(LivingTrafficAgent).GetMethod("MeasureRearPath", flags);
                    foreach (var sign in new[] { -1, 0, 1 })
                    {
                        var args = new object[] { 1.15f, sign, null, null, 0 };
                        var clear = (float)rearProbe.Invoke(car, args);
                        Debug.Log($"PB POCKET REAR sign={sign}; clear={clear}; blocker={args[2]}; point={args[3]}; reason={args[4]}");
                    }
                    Assert.That(reversed, Is.True, "Three blocked sides and a clear rear never produced physical reverse.");
                    Assert.That(escaped, Is.True, "Car did not leave the pocket within the 60-second observation; repeated rocking is not an exit.");
                    Assert.That(car.CollectibleBody.ScoreCommitted, Is.False);
                }
                finally
                {
                    var evidence = Environment.GetEnvironmentVariable("PB_DOWNTOWN_FAMILY_EVIDENCE_DIR");
                    if (!string.IsNullOrEmpty(evidence))
                    {
                        Directory.CreateDirectory(evidence);
                        File.WriteAllLines(Path.Combine(evidence, initiallyClosed ? "pocket-closed.csv" : "pocket-open.csv"), trace);
                    }
                    foreach (var wall in walls) if (wall != null) UnityEngine.Object.DestroyImmediate(wall);
                }
            }
        }

        private sealed class DowntownManeuverObservation
        {
            public float Started, Distance, MinimumRemaining=float.PositiveInfinity, ReversePath;
            public Vector3 Rear, Exit, Heading, PreviousPosition;
            public int Phase=-1, Attempts=-1;
            public bool Completed;
        }

        [UnityTest,Timeout(300000)]
        public IEnumerator DowntownTrafficReportsLateMovementAndRestoresPauseReset()
        {
            yield return LoadDowntownRuntime();
            var session=DowntownBindings().session;
            session.RestartSession();
            var agents=session.LivingTrafficCoordinator.Agents.ToArray();
            Assert.That(agents.Length,Is.EqualTo(105));
            Assert.That(session.CollectibleBodies.Count,Is.EqualTo(1579));
            var rows=new List<string>{"window,id,role,pathDistance,netDistance,maxSpeed,x,z,heading,phase,reason,activePlan,reverseAttempts,elapsed,state"};
            var immobile=new List<string>();
            var observeManeuvers=Environment.GetEnvironmentVariable("PB_DOWNTOWN_TRAFFIC_MANEUVERS")=="1";
            var planRows=new List<string>{"id,started,rearDistance,phase,attempts,elapsed,remaining,reversePath,spatialProgress,reason,x,z,rearX,rearZ,exitX,exitZ"};
            var planWatches=new Dictionary<int,DowntownManeuverObservation>();
            var completedLongPlans=0;
            var privateFlags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var plansField=typeof(LivingTrafficCoordinator).GetField("vehicleManeuvers",privateFlags);
            var startedAt=Time.fixedTime;
            for(var window=0;window<3;window++)
            {
                var initial=agents.Select(a=>a.Body.position).ToArray();
                var previous=initial.ToArray();var paths=new float[agents.Length];var speeds=new float[agents.Length];
                for(var frame=0;frame<1200;frame++)
                {
                    // Ordinary player-intent drive makes threats move through the actual saved traffic.
                    var time=Time.fixedTime-startedAt;
                    session.SetMoveIntentOverride(new Vector2(Mathf.Cos(time*.09f),Mathf.Sin(time*.09f))*.65f);
                    yield return new WaitForFixedUpdate();
                    for(var n=0;n<agents.Length;n++)
                    {
                        var p=agents[n].Body.position;
                        paths[n]+=Vector2.Distance(new Vector2(previous[n].x,previous[n].z),new Vector2(p.x,p.z));
                        speeds[n]=Mathf.Max(speeds[n],agents[n].Body.linearVelocity.magnitude);previous[n]=p;
                        AssertFinite(p,"saved traffic "+agents[n].StableInstanceId);
                        AssertFinite(agents[n].Body.linearVelocity,"saved traffic velocity "+agents[n].StableInstanceId);
                        if(observeManeuvers && frame%6==0 && agents[n].Role==LivingTrafficRole.Vehicle)
                        {
                            var order=agents[n].CoordinatorOrder;
                            var active=session.LivingTrafficCoordinator.TryGetVehicleManeuver(order,out var phase,out var rear,out var exit,out var heading,out var attempts,out var remaining,out var progress,out var elapsed,out var reason);
                            if(phase==0) continue;
                            var plan=((Array)plansField.GetValue(session.LivingTrafficCoordinator)).GetValue(order);
                            var planType=plan.GetType();
                            var distance=(float)planType.GetField("RearDistance").GetValue(plan);
                            if(distance<=2.3f) continue;
                            var planStarted=(float)planType.GetField("StartedAt").GetValue(plan);
                            if(!planWatches.TryGetValue(order,out var watch) || watch.Started!=planStarted)
                            {
                                watch=new DowntownManeuverObservation{Started=planStarted,Distance=distance,Rear=rear,Exit=exit,Heading=heading,PreviousPosition=p};
                                planWatches[order]=watch;
                            }
                            Assert.That(Vector3.Distance(rear,watch.Rear),Is.LessThan(.0001f));
                            Assert.That(Vector3.Distance(exit,watch.Exit),Is.LessThan(.0001f));
                            Assert.That(Vector3.Distance(heading,watch.Heading),Is.LessThan(.0001f));
                            Assert.That(attempts,Is.LessThanOrEqualTo(8));
                            if(active) Assert.That(elapsed,Is.LessThanOrEqualTo(32.02f));
                            if(watch.Phase==2) watch.ReversePath+=Vector2.Distance(new Vector2(p.x,p.z),new Vector2(watch.PreviousPosition.x,watch.PreviousPosition.z));
                            watch.PreviousPosition=p;watch.MinimumRemaining=Mathf.Min(watch.MinimumRemaining,remaining);
                            if(phase!=watch.Phase || attempts!=watch.Attempts)
                            {
                                planRows.Add(FormattableString.Invariant($"{agents[n].StableInstanceId},{planStarted:F3},{distance:F3},{phase},{attempts},{elapsed:F3},{remaining:F3},{watch.ReversePath:F3},{progress:F3},{reason},{p.x:F3},{p.z:F3},{rear.x:F3},{rear.z:F3},{exit.x:F3},{exit.z:F3}"));
                                watch.Phase=phase;watch.Attempts=attempts;
                            }
                            if(phase==5 && reason==0 && !watch.Completed && watch.ReversePath>2.3f && watch.MinimumRemaining<.36f)
                            {
                                watch.Completed=true;completedLongPlans++;
                                Debug.Log($"PB DOWNTOWN LONG PLAN COMPLETED id={agents[n].StableInstanceId}; certifiedRear={distance}; actualReversePath={watch.ReversePath}; minimumRemaining={watch.MinimumRemaining}; attempts={attempts}; elapsed={elapsed}; progress={progress}");
                            }
                        }
                    }
                }
                for(var n=0;n<agents.Length;n++)
                {
                    var net=Vector2.Distance(new Vector2(initial[n].x,initial[n].z),new Vector2(previous[n].x,previous[n].z));
                    var activePlan=session.LivingTrafficCoordinator.TryGetVehicleManeuver(agents[n].CoordinatorOrder,out var phase,out _,out _,out _,out var attempts,out _,out _,out var elapsed,out var reason);
                    var forward=agents[n].MotionRig.WorldPlanarForward(agents[n].Body.rotation);
                    var heading=Mathf.Atan2(forward.x,forward.z)*Mathf.Rad2Deg;
                    rows.Add(FormattableString.Invariant($"{window},{agents[n].StableInstanceId},{agents[n].Role},{paths[n]:F3},{net:F3},{speeds[n]:F3},{previous[n].x:F3},{previous[n].z:F3},{heading:F2},{phase},{reason},{activePlan},{attempts},{elapsed:F2},{agents[n].CollectibleBody.State}"));
                    if(paths[n]<.20f) immobile.Add($"window={window} {agents[n].StableInstanceId} path={paths[n]:F4}");
                }
                var evidenceFolder=Environment.GetEnvironmentVariable("PB_DOWNTOWN_FAMILY_EVIDENCE_DIR");
                if(!string.IsNullOrEmpty(evidenceFolder)){Directory.CreateDirectory(evidenceFolder);File.WriteAllLines(Path.Combine(evidenceFolder,"traffic-continuity.csv"),rows);if(observeManeuvers) File.WriteAllLines(Path.Combine(evidenceFolder,"traffic-long-plans.csv"),planRows);}
                Debug.Log($"PB DOWNTOWN LIVE window={window}; living={agents.Length}; stationary={paths.Count(d=>d<.20f)}; minPath={paths.Min()}; maxPath={paths.Max()}");
                if(window==0) Assert.That(paths.Min(),Is.GreaterThan(.20f),"An authored traffic actor never started moving.");
            }
            session.ClearMoveIntentOverride();
            yield return null; // Match an ordinary UI callback after the completed physics step.
            session.Pause();
            var snapshot=agents.Select(a=>a.Body.position).ToArray();var aperture=session.AperturePosition;
            for(var frame=0;frame<15;frame++) yield return null;
            var pauseDrift=Vector3.Distance(session.AperturePosition,aperture);
            for(var n=0;n<agents.Length;n++) pauseDrift=Mathf.Max(pauseDrift,Vector3.Distance(agents[n].Body.position,snapshot[n]));
            Debug.Log("PB DOWNTOWN PAUSE maxDrift="+pauseDrift);
            Assert.That(pauseDrift,Is.LessThan(.001f),"Pause moved an actor by more than one millimetre.");
            session.Resume();yield return new WaitForFixedUpdate();
            session.RestartSession();
            Assert.That(session.ScoreHalfUnits,Is.Zero);
            Assert.That(session.ActiveBodyCount,Is.EqualTo(session.CollectibleBodies.Count));
            foreach(var a in agents)
            {
                Assert.That(Vector3.Distance(a.Body.position,a.CollectibleBody.SpawnPosition),Is.LessThan(.001f));
                var active=session.LivingTrafficCoordinator.TryGetVehicleManeuver(a.CoordinatorOrder,out var phase,out _,out _,out _,out var attempts,out _,out _,out _,out _);
                Assert.That(active,Is.False);Assert.That(phase,Is.Zero);Assert.That(attempts,Is.Zero);
            }
            var folder=Environment.GetEnvironmentVariable("PB_DOWNTOWN_FAMILY_EVIDENCE_DIR");
            if(!string.IsNullOrEmpty(folder)){Directory.CreateDirectory(folder);File.WriteAllLines(Path.Combine(folder,"traffic-continuity.csv"),rows);}
            // The accepted baseline retains late traffic deadlocks. Report exact IDs
            // without turning a new universal continuity target into this slice's AC.
            Debug.Log("PB DOWNTOWN OPEN TRAFFIC RISK: "+string.Join("; ",immobile));
            if(observeManeuvers) Assert.That(completedLongPlans,Is.GreaterThan(0),"No observed physical completion of a >2.3m rear plan; do not claim the extension runtime-proven.");
        }

        [UnityTest,Timeout(180000)]
        public IEnumerator DowntownIndependentGroupPhysicallyRestoresAndScoresNextGeneration()
        {
            yield return LoadDowntownRuntime();
            var session=DowntownBindings().session; session.RestartSession();
            var group=SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaMicroScene>(true))
                .Where(g=>g.Bodies.All(b=>b.GetComponent<LivingTrafficAgent>()==null) && g.Bodies.Any(b=>b.Collectible.definition.stableId=="dx-def-SingleCrate"))
                .OrderBy(g=>g.ClusterId,StringComparer.Ordinal).First();
            foreach(var body in session.CollectibleBodies) if(!group.Bodies.Contains(body)) body.gameObject.SetActive(false);
            var target=group.Bodies.Where(b=>b.StableInstanceId.StartsWith("dx-",StringComparison.Ordinal) && b.Collectible.definition.stableId.Contains("SingleCrate")).OrderBy(b=>b.StableInstanceId).First();
            var initialGeneration=target.Generation;
            var constraints=group.Bodies.ToDictionary(b=>b,b=>b.Body.constraints);
            var ledger=new HashSet<string>();var duplicate=false;var targetScores=0;
            void Score(RuntimeCollectibleBody b,int value){if(!ledger.Add(b.StableInstanceId+":"+b.Generation)) duplicate=true;if(b==target)targetScores++;}
            session.ScoreCommitted+=Score;
            try
            {
                // Controlled geometry fixture: only the hole size/position changes; saved objects keep their authored physics.
                session.SetApertureDiameterForValidation(target.RequiredCaptureDiameter*1.18f*GrowthCurve.BaseDiameter/(ApertureVisualContract.OuterRadius*2f));
                for(var frame=0;frame<300 && target.State!=CaptureLifecycleState.Pooled;frame++)
                {var p=target.WorldBounds.center;session.SetAperturePositionForValidation(new Vector2(p.x,p.z));yield return new WaitForFixedUpdate();}
                Assert.That(target.State,Is.EqualTo(CaptureLifecycleState.Pooled));
                Assert.That(group.Bodies.Count(b=>b.State==CaptureLifecycleState.Pooled),Is.EqualTo(1),"An independent crate captured another body.");
                Assert.That(group.Generation,Is.Zero);
                foreach(var b in group.Bodies)
                {
                    if(b.State==CaptureLifecycleState.Pooled) continue;
                    session.SetApertureDiameterForValidation(24f);
                    for(var frame=0;frame<420 && b.State!=CaptureLifecycleState.Pooled;frame++)
                    {session.SetApertureDiameterForValidation(24f);var p=b.WorldBounds.center;session.SetAperturePositionForValidation(new Vector2(p.x,p.z));yield return new WaitForFixedUpdate();}
                    Assert.That(b.State,Is.EqualTo(CaptureLifecycleState.Pooled),b.StableInstanceId);
                }
                session.SetAperturePositionForValidation(new Vector2(60f,0f));
                var deadline=Time.fixedTime+15f;
                while(group.CompletedCycleCount<1 && Time.fixedTime<deadline) yield return new WaitForFixedUpdate();
                Assert.That(group.CompletedCycleCount,Is.EqualTo(1));
                foreach(var b in group.Bodies)
                {Assert.That(b.State,Is.EqualTo(CaptureLifecycleState.Grounded));Assert.That(b.Body.constraints,Is.EqualTo(constraints[b]));Assert.That(Vector3.Distance(b.Body.position,b.SpawnPosition),Is.LessThan(.05f));}
                Assert.That(target.Generation,Is.EqualTo(initialGeneration+1));
                session.SetApertureDiameterForValidation(target.RequiredCaptureDiameter*1.18f*GrowthCurve.BaseDiameter/(ApertureVisualContract.OuterRadius*2f));
                for(var frame=0;frame<300 && target.State!=CaptureLifecycleState.Pooled;frame++)
                {var p=target.WorldBounds.center;session.SetAperturePositionForValidation(new Vector2(p.x,p.z));yield return new WaitForFixedUpdate();}
                Assert.That(targetScores,Is.EqualTo(2));Assert.That(duplicate,Is.False);
                Debug.Log($"PB DOWNTOWN RESTORE group={group.ClusterId}; count={group.Bodies.Count}; cycle={group.CompletedCycleCount}; targetGeneration={target.Generation}; targetScores={targetScores}; duplicate={duplicate}");
            }
            finally{session.ScoreCommitted-=Score;}
            session.RestartSession();
            Assert.That(session.ScoreHalfUnits,Is.Zero);Assert.That(session.ActiveBodyCount,Is.EqualTo(session.CollectibleBodies.Count));
        }

        [UnityTest, Timeout(1800000)]
        public IEnumerator DowntownSavedFamiliesRejectAndPhysicallyCaptureInControlledBands()
        {
            Time.timeScale = 1f;
            var load = SceneManager.LoadSceneAsync("CityDowntown",LoadSceneMode.Single);
            while (!load.isDone) yield return null;
            yield return null;
            var bindings = SceneManager.GetActiveScene().GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            while (FrontendFlowController.Active == null || FrontendFlowController.Active.Route != FrontendRoute.Home) yield return null;
            FrontendFlowController.Active.SetSelectedMode(FrontendMatchMode.Solo);
            FrontendFlowController.Active.BeginStartRequest();
            yield return null;
            var session = bindings.session;
            var families = session.CollectibleBodies.GroupBy(b=>b.Collectible.definition.stableId).Select(g=>g.First()).OrderBy(b=>b.Collectible.definition.stableId).ToArray();
            var filter = Environment.GetEnvironmentVariable("PB_DOWNTOWN_FAMILIES");
            if (!string.IsNullOrEmpty(filter)) families=families.Where(b=>filter.Split(',').Any(f=>b.Collectible.definition.stableId.IndexOf(f,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            Assert.That(families,Is.Not.Empty);
            var requestedBands=Environment.GetEnvironmentVariable("PB_DOWNTOWN_BANDS");
            var bands=string.IsNullOrEmpty(requestedBands)?new[]{"small","partial","full"}:requestedBands.Split(',');
            Assert.That(bands.Length,Is.InRange(1,3));
            Assert.That(bands.Distinct().Count(),Is.EqualTo(bands.Length));
            Assert.That(bands.All(b=>b=="small" || b=="partial" || b=="full"),Is.True,"Unknown Downtown family band.");
            var failures = new List<string>();
            var records = new List<string>{"family,body,band,opening,required,states,descent,planarMovement,fallingFrames,scoreEvents,committed,pooled"};
            foreach (var target in families)
            {
            if(failures.Count>0) break;
            foreach (var band in bands)
            {
                session.RestartSession();
                foreach (var other in session.CollectibleBodies) if(other!=target) other.gameObject.SetActive(false);
                var required=target.RequiredCaptureDiameter;
                var opening=Mathf.Min(20.22858f,required*(band=="small"?.55f:band=="partial"?1.02f:1.18f));
                session.SetApertureDiameterForValidation(opening * GrowthCurve.BaseDiameter / (ApertureVisualContract.OuterRadius * 2f));
                // Validation controls only the hole; the authored target keeps its full saved colliders, mass and pose.
                var before=target.Body.position;
                var initialY=target.WorldBounds.min.y;
                var minY=initialY; var maxMovement=0f;
                var initialOpening=session.VisibleOpeningDiameter;
                var scoreCount=0; var fallingFrames=0;
                var states=new List<CaptureLifecycleState>{target.State};
                void Score(RuntimeCollectibleBody body,int value){if(body==target) scoreCount++;}
                session.ScoreCommitted+=Score;
                if(target.GetComponent<PolarityBrawl.Runtime.LivingTraffic.LivingTrafficAgent>()!=null && band=="full")
                { session.SetMoveIntentOverride(Vector2.right); session.SetTurboRequestForValidation(true); }
                try
                {
                    var limit=band=="full"?420:90;
                    for(var frame=0;frame<limit;frame++)
                    {
                        var center=target.WorldBounds.center;
                        session.SetAperturePositionForValidation(new Vector2(center.x,center.z));
                        yield return new WaitForFixedUpdate();
                        if(target.State!=states[states.Count-1]) states.Add(target.State);
                        if(target.State==CaptureLifecycleState.Falling) fallingFrames++;
                        if(target.State!=CaptureLifecycleState.Pooled)
                        {
                            minY=Mathf.Min(minY,target.WorldBounds.min.y);
                            maxMovement=Mathf.Max(maxMovement,Vector2.Distance(new Vector2(before.x,before.z),new Vector2(target.Body.position.x,target.Body.position.z)));
                        }
                        if(target.State==CaptureLifecycleState.Pooled) break;
                    }
                    var moved=maxMovement;
                    var row=$"{target.Collectible.definition.stableId},{target.StableInstanceId},{band},{initialOpening:F4},{required:F4},{string.Join(">",states)},{initialY-minY:F4},{moved:F4},{fallingFrames},{scoreCount},{target.ScoreCommitted},{target.State==CaptureLifecycleState.Pooled}";
                    records.Add(row); Debug.Log("PB DOWNTOWN FAMILY "+row);
                    if(band=="full" && (!target.ScoreCommitted || scoreCount!=1 || fallingFrames<3 || target.State!=CaptureLifecycleState.Pooled)) failures.Add(row);
                    if(band!="full" && (target.ScoreCommitted || scoreCount!=0 || target.WorldBounds.max.y < .1f)) failures.Add(row);
                    AssertFinite(target.Body.position,"Downtown family "+target.StableInstanceId);
                }
                finally {session.ScoreCommitted-=Score;session.ClearTurboRequestOverrideForValidation();session.ClearMoveIntentOverride();}
                if(failures.Count>0) break;
            }
            }
            var folder=Environment.GetEnvironmentVariable("PB_DOWNTOWN_FAMILY_EVIDENCE_DIR");
            if(!string.IsNullOrEmpty(folder)){Directory.CreateDirectory(folder);File.WriteAllLines(Path.Combine(folder,"family-bands.csv"),records);}
            Assert.That(failures,Is.Empty,"Saved family physical band failures: "+string.Join("\n",failures));
        }

        [UnityTest]
        public IEnumerator FriendlyPauseMenu_SavedCopySettingsAndEveryActionRemainFunctional()
        {
            var preferenceKey = FriendlyPauseMenuController.MasterVolumePreferenceKey;
            var hadSavedVolume = PlayerPrefs.HasKey(preferenceKey);
            var savedVolume = PlayerPrefs.GetFloat(preferenceKey, 1f);
            var originalListenerVolume = AudioListener.volume;
            try
            {
                PlayerPrefs.SetFloat(preferenceKey, 1f);
                yield return LoadRc();
                var bindings = Bindings();
                var session = bindings.session;
                var hud = bindings.hud;

                Assert.That(hud.PauseTitleText.text, Is.EqualTo("PAUSED"));
                Assert.That(ButtonCopy(hud.ResumeButton), Is.EqualTo("RESUME"));
                Assert.That(ButtonCopy(hud.SettingsButton), Is.EqualTo("SETTINGS"));
                Assert.That(ButtonCopy(hud.PausedRestartButton), Is.EqualTo("RESTART"));
                Assert.That(ButtonCopy(hud.ExitToMenuButton), Is.EqualTo("EXIT TO MENU"));
                Assert.That(hud.SettingsTitleText.text, Is.EqualTo("SETTINGS"));
                Assert.That(ButtonCopy(hud.SettingsBackButton), Is.EqualTo("BACK"));
                Assert.That(hud.MainMenuTitleText.text, Is.EqualTo("MAIN MENU"));
                Assert.That(hud.MainMenuGameTitleText.text, Is.EqualTo("POLARITY BRAWL"));
                Assert.That(hud.MainMenuHintText.text, Is.EqualTo("READY FOR ANOTHER ROUND?"));
                Assert.That(ButtonCopy(hud.MainMenuPlayButton), Is.EqualTo("PLAY"));
                Assert.That(ButtonCopy(hud.MainMenuBackButton), Is.EqualTo("BACK"));

                hud.PauseButton.onClick.Invoke();
                yield return null;
                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Paused));
                Assert.That(Time.timeScale, Is.Zero);
                Assert.That(hud.PauseMenuView.activeSelf, Is.True);

                hud.SettingsButton.onClick.Invoke();
                yield return null;
                Assert.That(hud.SettingsPanel.activeSelf, Is.True);
                Assert.That(hud.PauseMenuView.activeSelf, Is.False);
                Assert.That(EventSystem.current.currentSelectedGameObject,
                    Is.EqualTo(hud.MasterVolumeSlider.gameObject));
                var volumeMove = new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Left };
                ExecuteEvents.Execute(hud.MasterVolumeSlider.gameObject, volumeMove, ExecuteEvents.moveHandler);
                Assert.That(hud.MasterVolumeSlider.value, Is.LessThan(1f),
                    "Keyboard/gamepad horizontal input must change the selected volume slider.");
                var backMove = new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Down };
                ExecuteEvents.Execute(hud.MasterVolumeSlider.gameObject, backMove, ExecuteEvents.moveHandler);
                Assert.That(EventSystem.current.currentSelectedGameObject,
                    Is.EqualTo(hud.SettingsBackButton.gameObject));
                var sliderMove = new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Up };
                ExecuteEvents.Execute(hud.SettingsBackButton.gameObject, sliderMove, ExecuteEvents.moveHandler);
                Assert.That(EventSystem.current.currentSelectedGameObject,
                    Is.EqualTo(hud.MasterVolumeSlider.gameObject));
                hud.MasterVolumeSlider.value = 0.37f;
                Assert.That(AudioListener.volume, Is.EqualTo(0.37f).Within(0.001f));
                Assert.That(PlayerPrefs.GetFloat(preferenceKey), Is.EqualTo(0.37f).Within(0.001f));
                Assert.That(hud.MasterVolumeValueText.text, Is.EqualTo("37%"));

                hud.SettingsBackButton.onClick.Invoke();
                yield return null;
                Assert.That(hud.PauseMenuView.activeSelf, Is.True);
                Assert.That(hud.SettingsPanel.activeSelf, Is.False);

                hud.ExitToMenuButton.onClick.Invoke();
                yield return null;
                Assert.That(hud.MainMenuPanel.activeSelf, Is.True);
                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Paused));
                hud.MainMenuBackButton.onClick.Invoke();
                yield return null;
                Assert.That(hud.PauseMenuView.activeSelf, Is.True);
                Assert.That(hud.MainMenuPanel.activeSelf, Is.False);

                hud.ExitToMenuButton.onClick.Invoke();
                hud.MainMenuPlayButton.onClick.Invoke();
                yield return null;
                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Playing));
                Assert.That(Time.timeScale, Is.EqualTo(1f));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);

                session.Pause();
                hud.PausedRestartButton.onClick.Invoke();
                yield return null;
                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Playing));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);

                session.Pause();
                hud.ResumeButton.onClick.Invoke();
                yield return null;
                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Playing));
                Assert.That(Time.timeScale, Is.EqualTo(1f));
            }
            finally
            {
                Time.timeScale = 1f;
                AudioListener.volume = originalListenerVolume;
                if (hadSavedVolume) PlayerPrefs.SetFloat(preferenceKey, savedVolume);
                else PlayerPrefs.DeleteKey(preferenceKey);
                PlayerPrefs.Save();
            }
        }

        [UnityTest]
        public IEnumerator Ac02_SavedMotorNormalizesDiagonalRespondsWithinTwoStepsAndStopsWithinQuarterSecond()
        {
            yield return LoadRc();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);

            var axial = new MotorTrialMetrics();
            var diagonal = new MotorTrialMetrics();
            yield return RunMotorTrial(session, new Vector2(-5f, 2f), Vector2.right, axial);
            yield return RunMotorTrial(session, new Vector2(-5f, -2f), Vector2.one, diagonal);

            Assert.That(axial.ResponseStep, Is.InRange(1, 2));
            Assert.That(diagonal.ResponseStep, Is.InRange(1, 2));
            Assert.That(axial.SteadySpeed, Is.GreaterThan(0f));
            Assert.That(diagonal.SteadySpeed, Is.GreaterThan(0f));
            var diagonalExcess01 = Mathf.Abs(diagonal.SteadySpeed - axial.SteadySpeed) / axial.SteadySpeed;
            Assert.That(diagonalExcess01, Is.LessThanOrEqualTo(0.01f));
            Assert.That(axial.ResidualSpeedAtQuarterSecond, Is.LessThanOrEqualTo(0.05f));
            Assert.That(diagonal.ResidualSpeedAtQuarterSecond, Is.LessThanOrEqualTo(0.05f));
            Assert.That(session.MoveIntent.magnitude, Is.Zero.Within(0.0001f));
            Debug.Log($"PB RC AC02 METRICS PASS: axial={axial.SteadySpeed:F4}mps; diagonal={diagonal.SteadySpeed:F4}mps; delta={diagonalExcess01 * 100f:F3}pct; axialResponse={axial.ResponseStep}steps; diagonalResponse={diagonal.ResponseStep}steps; axialResidual025={axial.ResidualSpeedAtQuarterSecond:F4}mps; diagonalResidual025={diagonal.ResidualSpeedAtQuarterSecond:F4}mps");
        }

        [UnityTest]
        public IEnumerator Ac03_SavedBoundaryRetainsTangentAndRejectsOutwardMotionWithoutJitterOrTeleport()
        {
            yield return LoadRc();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);

            var outwardAndTangent = Vector2.one;
            session.SetAperturePositionForValidation(new Vector2(-5f, -10f));
            session.SetMoveIntentOverride(outwardAndTangent);
            var freeWindowStart = Vector3.zero;
            var freeWindowEnd = Vector3.zero;
            for (var step = 1; step <= 30; step++)
            {
                yield return new WaitForFixedUpdate();
                if (step == 20) freeWindowStart = session.AperturePosition;
                if (step == 30) freeWindowEnd = session.AperturePosition;
            }
            var freeTangentialSetpoint = Mathf.Abs(freeWindowEnd.z - freeWindowStart.z) / (10f * Time.fixedDeltaTime);
            var freeSpeedSetpoint = freeTangentialSetpoint / Mathf.Abs(outwardAndTangent.normalized.y);
            session.ClearMoveIntentOverride();

            var visualRadius = session.VisualDiameter * 0.5f;
            var boundaryInset = visualRadius + 0.08f;
            var boundaryStart = new Vector2(56f - boundaryInset - 0.05f, -10f);
            session.SetAperturePositionForValidation(boundaryStart);
            Assert.That(session.SignedBoundaryDistanceForValidation,
                Is.EqualTo(boundaryInset + 0.05f).Within(0.001f));
            var sessionInstanceId = session.GetInstanceID();
            var apertureInstanceId = session.AperturePosition;
            var previousPosition = session.AperturePosition;
            var minimumSignedDistance = float.PositiveInfinity;
            var maximumNormalSpeedAfterQuarterSecond = 0f;
            var maximumStepDistance = 0f;
            var lastTwoSecondMinX = float.PositiveInfinity;
            var lastTwoSecondMaxX = float.NegativeInfinity;
            var tangentWindowStartZ = 0f;
            var tangentWindowEndZ = 0f;
            session.SetMoveIntentOverride(outwardAndTangent);
            for (var step = 1; step <= 180; step++)
            {
                yield return new WaitForFixedUpdate();
                var position = session.AperturePosition;
                var stepDelta = position - previousPosition;
                maximumStepDistance = Mathf.Max(maximumStepDistance, stepDelta.magnitude);
                minimumSignedDistance = Mathf.Min(minimumSignedDistance, session.SignedBoundaryDistanceForValidation);
                if (step == 15) tangentWindowStartZ = position.z;
                if (step == 180) tangentWindowEndZ = position.z;
                if (step >= 15)
                    maximumNormalSpeedAfterQuarterSecond = Mathf.Max(maximumNormalSpeedAfterQuarterSecond,
                        Mathf.Abs(stepDelta.x) / Time.fixedDeltaTime);
                if (step >= 61)
                {
                    lastTwoSecondMinX = Mathf.Min(lastTwoSecondMinX, position.x);
                    lastTwoSecondMaxX = Mathf.Max(lastTwoSecondMaxX, position.x);
                }
                previousPosition = position;
            }
            session.ClearMoveIntentOverride();

            var tangentialSpeed = Mathf.Abs(tangentWindowEndZ - tangentWindowStartZ) / (165f * Time.fixedDeltaTime);
            var tangentialRetention01 = tangentialSpeed / freeTangentialSetpoint;
            var normalJitterPeakToPeak = lastTwoSecondMaxX - lastTwoSecondMinX;
            Assert.That(minimumSignedDistance, Is.GreaterThanOrEqualTo(boundaryInset - 0.02f));
            Assert.That(maximumNormalSpeedAfterQuarterSecond, Is.LessThanOrEqualTo(0.05f));
            Assert.That(tangentialRetention01, Is.GreaterThanOrEqualTo(0.85f));
            Assert.That(normalJitterPeakToPeak, Is.LessThanOrEqualTo(0.03f));
            Assert.That(maximumStepDistance, Is.LessThanOrEqualTo(freeSpeedSetpoint * Time.fixedDeltaTime * 1.05f + 0.001f),
                "Aperture movement contained a reset/teleport-sized discontinuity.");
            Assert.That(session.GetInstanceID(), Is.EqualTo(sessionInstanceId));
            Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Playing));
            Assert.That(Vector2.Distance(new Vector2(session.AperturePosition.x, session.AperturePosition.z), session.SpawnXZ), Is.GreaterThan(1f));
            Assert.That(session.AperturePosition.x, Is.GreaterThan(boundaryStart.x),
                "Center did not reach the inset boundary edge.");
            Assert.That(session.SignedBoundaryDistanceForValidation,
                Is.EqualTo(boundaryInset).Within(0.02f));
            Assert.That(session.AperturePosition.x + visualRadius, Is.LessThanOrEqualTo(55.94f),
                "The full visible bowl crossed the arena boundary safety margin.");
            AssertFinite(session.AperturePosition, "AC03 boundary position");
            AssertFinite(apertureInstanceId, "AC03 starting boundary position");
            Debug.Log($"PB RC AC03 METRICS PASS: minSignedDistance={minimumSignedDistance:F5}m; maxNormalAfter025={maximumNormalSpeedAfterQuarterSecond:F4}mps; freeTangent={freeTangentialSetpoint:F4}mps; edgeTangent={tangentialSpeed:F4}mps; retention={tangentialRetention01 * 100f:F2}pct; jitterLast2s={normalJitterPeakToPeak:F5}m; maxStep={maximumStepDistance:F5}m; finalCenterX={session.AperturePosition.x:F4}; visualOuterX={session.AperturePosition.x + visualRadius:F4}");
        }

        [UnityTest]
        public IEnumerator Ac04_SavedFollowCameraKeepsTwentySecondRouteSafeRestAnchorFixedPoseZoomAndEdgeFraming()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            var camera = bindings.gameplayCamera;
            session.RestartSession();
            yield return null;
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);

            session.SetAperturePositionForValidation(new Vector2(13.95f, -8f));
            yield return null;
            var fixedRotation = camera.transform.rotation;
            var expectedRotation = Quaternion.Euler(bindings.followCamera.FixedEulerAngles);
            Assert.That(Quaternion.Angle(fixedRotation, expectedRotation), Is.LessThanOrEqualTo(0.001f),
                "Saved follow camera did not apply the exact authored yaw/tilt.");
            Assert.That(bindings.followCamera.SafeViewportMin, Is.EqualTo(new Vector2(0.35f, 0.45f)));
            Assert.That(bindings.followCamera.SafeViewportMax, Is.EqualTo(new Vector2(0.65f, 0.70f)));
            var fixedOrthoSize = camera.orthographicSize;
            var frameSampler = camera.gameObject.AddComponent<ReleaseCandidateCameraFrameSampler>();
            frameSampler.Begin(session, camera, fixedRotation, fixedOrthoSize);
            var route = new[]
            {
                new Vector2(-8f, -8f), new Vector2(-8f, 8f),
                new Vector2(8f, 8f), new Vector2(8f, -8f)
            };
            var waypointIndex = 0;
            var routeStart = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - routeStart < 20f)
            {
                var actorXZ = new Vector2(session.AperturePosition.x, session.AperturePosition.z);
                var toWaypoint = route[waypointIndex] - actorXZ;
                if (toWaypoint.magnitude < 0.75f)
                {
                    waypointIndex = (waypointIndex + 1) % route.Length;
                    toWaypoint = route[waypointIndex] - actorXZ;
                }
                session.SetMoveIntentOverride(toWaypoint.normalized);
                yield return null;
            }
            var routeSeconds = Time.realtimeSinceStartup - routeStart;
            frameSampler.Stop();
            session.ClearMoveIntentOverride();

            var safeRatio = frameSampler.SafeSamples / (float)frameSampler.TotalSamples;
            Assert.That(frameSampler.TotalSamples, Is.GreaterThan(100), "Twenty-second route produced too few rendered samples.");
            Assert.That(safeRatio, Is.GreaterThanOrEqualTo(0.99f));
            Assert.That(frameSampler.MaximumRotationDrift, Is.LessThanOrEqualTo(0.001f));
            Assert.That(frameSampler.MaximumZoomDrift, Is.LessThanOrEqualTo(0.0001f));

            var restStart = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - restStart < 0.75f)
                yield return null;
            var restViewport = camera.WorldToViewportPoint(session.AperturePosition);
            Assert.That(restViewport.x, Is.InRange(0.47f, 0.53f));
            Assert.That(restViewport.y, Is.InRange(0.455f, 0.465f));

            Assert.That(session.VisualDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(1)).Within(0.0001f));
            var rotationBeforeGrowth = camera.transform.rotation;
            var zoomBeforeGrowth = camera.orthographicSize;
            session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count));
            var growthObservationStart = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - growthObservationStart < 0.60f)
                yield return null;
            Assert.That(session.VisualDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count)).Within(0.0001f));
            Assert.That(camera.orthographicSize, Is.EqualTo(zoomBeforeGrowth).Within(0.0001f));
            Assert.That(Quaternion.Angle(rotationBeforeGrowth, camera.transform.rotation), Is.LessThanOrEqualTo(0.001f));

            session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(1));
            session.SetAperturePositionForValidation(new Vector2(14f, 0f));
            yield return null;
            var apertureRadius = session.VisualDiameter * 0.5f;
            var apertureSamples = new[]
            {
                new Vector3(14f - apertureRadius, 0.138f, 0f),
                new Vector3(14f + apertureRadius, 0.138f, 0f),
                new Vector3(14f, 0.138f, -apertureRadius),
                new Vector3(14f, 0.138f, apertureRadius)
            };
            var perimeterSamples = new[]
            {
                new Vector3(14f, 0.12f, -2f),
                new Vector3(14f, 0.12f, 0f),
                new Vector3(14f, 0.12f, 2f)
            };
            var minimumApertureMargin = apertureSamples.Min(point => ViewportMargin(camera.WorldToViewportPoint(point)));
            var minimumPerimeterMargin = perimeterSamples.Min(point => ViewportMargin(camera.WorldToViewportPoint(point)));
            var apronViewport = camera.WorldToViewportPoint(new Vector3(16.5f, 0.12f, 0f));
            var apronMargin = ViewportMargin(apronViewport);
            Assert.That(minimumApertureMargin, Is.GreaterThan(0f), "Aperture silhouette left the edge viewport.");
            Assert.That(minimumPerimeterMargin, Is.GreaterThan(0f), "Visible arena perimeter left the edge viewport.");
            Assert.That(apronViewport.z, Is.GreaterThan(0f));
            Assert.That(apronMargin, Is.GreaterThan(0f), "The required 2.5 m exterior apron is not visible at the edge.");
            Assert.That(camera.orthographicSize, Is.EqualTo(fixedOrthoSize).Within(0.0001f));
            Assert.That(Quaternion.Angle(fixedRotation, camera.transform.rotation), Is.LessThanOrEqualTo(0.001f));
            Debug.Log($"PB RC AC04 METRICS PASS: renderedSamples={frameSampler.TotalSamples}; safeSamples={frameSampler.SafeSamples}; safeRatio={safeRatio * 100f:F3}pct; routeSeconds={routeSeconds:F3}; aspect={(Screen.width > Screen.height ? "landscape" : "portrait")}; authoredOffset={bindings.followCamera.RelativeOffset}; restViewport=({restViewport.x:F4},{restViewport.y:F4}); rotationDrift={frameSampler.MaximumRotationDrift:F5}deg; zoomDrift={frameSampler.MaximumZoomDrift:F5}; L1={GrowthCurve.DiameterForLevel(1):F3}m; L7={GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count):F3}m; edgeApertureMargin={minimumApertureMargin:F4}; edgePerimeterMargin={minimumPerimeterMargin:F4}; apron2p5Margin={apronMargin:F4}");
            UnityEngine.Object.Destroy(frameSampler);
        }

        [UnityTest]
        public IEnumerator MovementBoundaryCameraSmoke_AnalyticMotorMovesDiagonallyStaysFiniteAndKeepsCameraSafe()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return null;

            var start = session.AperturePosition;
            var maximumIntentMagnitude = 0f;
            var viewportMin = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var viewportMax = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            session.SetMoveIntentOverride(Vector2.one);
            for (var frame = 0; frame < 60; frame++)
            {
                yield return new WaitForFixedUpdate();
                maximumIntentMagnitude = Mathf.Max(maximumIntentMagnitude, session.MoveIntent.magnitude);
                var viewport = bindings.gameplayCamera.WorldToViewportPoint(session.AperturePosition);
                viewportMin = Vector2.Min(viewportMin, viewport);
                viewportMax = Vector2.Max(viewportMax, viewport);
            }
            session.ClearMoveIntentOverride();

            var displacement = session.AperturePosition - start;
            Assert.That(displacement.x, Is.GreaterThan(2f));
            Assert.That(displacement.z, Is.GreaterThan(2f));
            Assert.That(Mathf.Abs(displacement.x - displacement.z), Is.LessThan(0.1f));
            Assert.That(maximumIntentMagnitude, Is.LessThanOrEqualTo(1.01f));
            Assert.That(session.ContainsAperturePosition(), Is.True);
            Assert.That(viewportMin.x, Is.GreaterThanOrEqualTo(0.35f));
            Assert.That(viewportMax.x, Is.LessThanOrEqualTo(0.65f));
            Assert.That(viewportMin.y, Is.GreaterThanOrEqualTo(0.45f));
            Assert.That(viewportMax.y, Is.LessThanOrEqualTo(0.70f));
            var expectedOrtho = Screen.width > Screen.height
                ? bindings.followCamera.LandscapeOrthographicSize
                : bindings.followCamera.PortraitOrthographicSize;
            Assert.That(bindings.gameplayCamera.orthographicSize, Is.EqualTo(expectedOrtho).Within(0.0001f));

            session.SetAperturePositionForValidation(new Vector2(13.8f, 2f));
            var edgeStart = session.AperturePosition;
            session.SetMoveIntentOverride(new Vector2(1f, 0.65f));
            for (var frame = 0; frame < 90; frame++) yield return new WaitForFixedUpdate();
            session.ClearMoveIntentOverride();
            Assert.That(session.ContainsAperturePosition(), Is.True, "Aperture escaped the finite polygon.");
            Assert.That(session.AperturePosition.z, Is.GreaterThan(edgeStart.z + 0.2f), "Boundary clamp discarded tangential motion.");
            AssertFinite(session.AperturePosition, "aperture boundary position");
        }

        [UnityTest]
        public IEnumerator Ac05_ExactOffsetCylinderFallsRotatesCommitsOnceAndPoolsWithinFrozenDeadlines()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var body = session.CollectibleBodies
                .OrderBy(item => item.StableInstanceId, StringComparer.Ordinal)
                .First();
            foreach (var otherBody in session.CollectibleBodies)
                if (otherBody != body) otherBody.gameObject.SetActive(false);

            var fixturePosition = new Vector3(0f, 0.12f, -8.5f);
            ConfigureExactCylinderFixture(body, fixturePosition, 0.60f, 0.80f, 1f);
            bindings.contactModifier.SetPhysicalApertureBodies(session.CollectibleBodies);
            session.SetApertureDiameterForValidation(1.00f);
            session.SetAperturePositionForValidation(new Vector2(fixturePosition.x - 1.00f, fixturePosition.z));
            for (var settleStep = 0; settleStep < 8; settleStep++) yield return new WaitForFixedUpdate();

            Assert.That(body.Body.mass, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(body.transform.lossyScale, Is.EqualTo(Vector3.one));
            Assert.That(body.WorldBounds.size.x, Is.EqualTo(0.60f).Within(0.015f));
            Assert.That(body.WorldBounds.size.z, Is.EqualTo(0.60f).Within(0.015f));
            Assert.That(session.CaptureDiameter, Is.EqualTo(1.00f).Within(0.0001f));
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));

            var value = body.ValueHalfUnits;
            var observed = new HashSet<CaptureLifecycleState> { body.State };
            var initialCenterY = body.WorldBounds.center.y;
            var initialRotation = body.Body.rotation;
            var maximumRotationDegrees = 0f;
            var entryStep = -1;
            var rimStep = -1;
            var physicalEntryTime = -1f;
            var fallingSeconds = -1f;
            var descentSeconds = -1f;
            var commitSeconds = -1f;
            var poolSeconds = -1f;
            var observedScoreEvents = 0;
            Action<RuntimeCollectibleBody, int> scoreHandler = (committedBody, _) =>
            {
                if (committedBody == body) observedScoreEvents++;
            };
            session.ScoreCommitted += scoreHandler;
            bindings.contactModifier.ResetDiagnostics();

            const float startOffset = -1.00f;
            const float finalOffset = -0.05f;
            const float sweepPerStep = 0.04f;
            for (var step = 1; step <= 180 && poolSeconds < 0f; step++)
            {
                var offset = Mathf.Min(finalOffset, startOffset + sweepPerStep * step);
                session.SetAperturePositionForValidation(new Vector2(fixturePosition.x + offset, fixturePosition.z));
                body.Body.WakeUp();
                yield return new WaitForFixedUpdate();
                observed.Add(body.State);
                maximumRotationDegrees = Mathf.Max(maximumRotationDegrees, Quaternion.Angle(initialRotation, body.Body.rotation));
                if (entryStep < 0 && body.State != CaptureLifecycleState.Grounded) entryStep = step;
                if (rimStep < 0 && body.State == CaptureLifecycleState.RimContact) rimStep = step;
                if (physicalEntryTime < 0f && body.IsFullyInsideAperture(
                        session.AperturePosition, session.VisibleOpeningDiameter * 0.5f))
                    physicalEntryTime = Time.fixedTime;
                if (physicalEntryTime < 0f) continue;
                if (fallingSeconds < 0f && (body.State == CaptureLifecycleState.Falling || body.ScoreCommitted))
                    fallingSeconds = Time.fixedTime - physicalEntryTime;
                if (descentSeconds < 0f && initialCenterY - body.WorldBounds.center.y >= 0.50f)
                    descentSeconds = Time.fixedTime - physicalEntryTime;
                if (commitSeconds < 0f && body.ScoreCommitted)
                    commitSeconds = Time.fixedTime - physicalEntryTime;
                if (body.State == CaptureLifecycleState.Pooled)
                    poolSeconds = Time.fixedTime - physicalEntryTime;
            }
            session.ScoreCommitted -= scoreHandler;

            Assert.That(bindings.contactModifier.IgnoredContactCount, Is.GreaterThan(0), "No support contact was actually modified.");
            Assert.That(entryStep, Is.GreaterThan(0));
            Assert.That(rimStep, Is.GreaterThanOrEqualTo(entryStep));
            var rimDelaySteps = rimStep - entryStep + 1;
            Assert.That(rimDelaySteps, Is.LessThanOrEqualTo(2), "RimContact exceeded two fixed steps after physical aperture entry.");
            Assert.That(observed, Does.Contain(CaptureLifecycleState.RimContact));
            Assert.That(observed, Does.Contain(CaptureLifecycleState.Falling));
            Assert.That(observed, Does.Contain(CaptureLifecycleState.CaptureCommitted));
            Assert.That(fallingSeconds, Is.InRange(0f, 0.35f));
            Assert.That(descentSeconds, Is.InRange(0f, 0.75f));
            Assert.That(maximumRotationDegrees, Is.GreaterThanOrEqualTo(15f));
            Assert.That(commitSeconds, Is.InRange(0f, 1.25f));
            Assert.That(poolSeconds, Is.InRange(0f, 2.0f));
            Assert.That(Mathf.Abs((fixturePosition.x + finalOffset) - fixturePosition.x), Is.EqualTo(0.05f).Within(0.0001f));
            Assert.That(Vector3.Distance(new Vector3(fixturePosition.x + startOffset, 0f, fixturePosition.z),
                new Vector3(fixturePosition.x + finalOffset, 0f, fixturePosition.z)), Is.GreaterThanOrEqualTo(0.95f));
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            Assert.That(body.gameObject.activeSelf, Is.False);
            yield return null;
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(value));
            Assert.That(session.ScoreEventCount, Is.EqualTo(1));
            Assert.That(observedScoreEvents, Is.EqualTo(1));
            var committedScore = session.Snapshot.scoreHalfUnits;
            for (var frame = 0; frame < 30; frame++) yield return new WaitForFixedUpdate();
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(committedScore));
            Assert.That(session.ScoreEventCount, Is.EqualTo(1), "Pooled body scored more than once.");
            Assert.That(observedScoreEvents, Is.EqualTo(1));
            Debug.Log($"PB RC AC05 METRICS PASS: rimSteps={rimDelaySteps}; falling={fallingSeconds:F3}s; descent050={descentSeconds:F3}s; rotation={maximumRotationDegrees:F1}deg; commit={commitSeconds:F3}s; pool={poolSeconds:F3}s; scoreEvents={observedScoreEvents}");
        }

        [UnityTest]
        public IEnumerator Ac06_EqualFootprintShortAndTallPrimitiveBodiesFallAndCommitWithMatchedTiming()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var fixtures = session.CollectibleBodies
                .OrderBy(item => item.StableInstanceId, StringComparer.Ordinal)
                .Take(2)
                .ToArray();
            Assert.That(fixtures.Length, Is.EqualTo(2));
            foreach (var otherBody in session.CollectibleBodies)
                if (!fixtures.Contains(otherBody)) otherBody.gameObject.SetActive(false);

            var shortPosition = new Vector3(-2f, 0.12f, -8.5f);
            var tallPosition = new Vector3(2f, 0.12f, -8.5f);
            ConfigureExactBoxFixture(fixtures[0], shortPosition, 0.50f, 0.50f, "short");
            ConfigureExactBoxFixture(fixtures[1], tallPosition, 0.50f, 3.00f, "tall");
            Physics.SyncTransforms();
            for (var settleStep = 0; settleStep < 8; settleStep++) yield return new WaitForFixedUpdate();

            Assert.That(fixtures[0].transform.lossyScale, Is.EqualTo(Vector3.one));
            Assert.That(fixtures[1].transform.lossyScale, Is.EqualTo(Vector3.one));
            Assert.That(fixtures[0].WorldBounds.size.x, Is.EqualTo(0.50f).Within(0.01f));
            Assert.That(fixtures[1].WorldBounds.size.x, Is.EqualTo(0.50f).Within(0.01f));
            Assert.That(fixtures[0].WorldBounds.size.z, Is.EqualTo(0.50f).Within(0.01f));
            Assert.That(fixtures[1].WorldBounds.size.z, Is.EqualTo(0.50f).Within(0.01f));
            Assert.That(fixtures[0].WorldBounds.size.y, Is.EqualTo(0.50f).Within(0.01f));
            Assert.That(fixtures[1].WorldBounds.size.y, Is.EqualTo(3.00f).Within(0.01f));

            var shortTiming = new PhysicalCaptureTiming();
            var tallTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderExactBody(session, bindings.contactModifier, fixtures[0], shortPosition, shortTiming);
            yield return SweepApertureUnderExactBody(session, bindings.contactModifier, fixtures[1], tallPosition, tallTiming);

            Assert.That(shortTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(tallTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(shortTiming.FallingSeconds, Is.GreaterThanOrEqualTo(0f));
            Assert.That(tallTiming.FallingSeconds, Is.GreaterThanOrEqualTo(0f));
            Assert.That(fixtures[0].ScoreCommitted, Is.True, "The 0.50 m-high body did not physically commit.");
            Assert.That(fixtures[1].ScoreCommitted, Is.True, "The 3.00 m-high body did not physically commit.");
            var fallingStartDelta = Mathf.Abs(shortTiming.FallingSeconds - tallTiming.FallingSeconds);
            Assert.That(fallingStartDelta, Is.LessThanOrEqualTo(0.25f));
            Assert.That(session.ScoreEventCount, Is.EqualTo(2));
            yield return null;
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(fixtures.Sum(body => body.ValueHalfUnits)));
            Debug.Log($"PB RC AC06 METRICS PASS: shortFalling={shortTiming.FallingSeconds:F3}s; tallFalling={tallTiming.FallingSeconds:F3}s; delta={fallingStartDelta:F3}s; shortCommit={shortTiming.CommitSeconds:F3}s; tallCommit={tallTiming.CommitSeconds:F3}s; scoreEvents={session.ScoreEventCount}");
        }

        [UnityTest]
        public IEnumerator Ac07_ExactBoardRetainsOutsideSupportAtDiameterOneAndCommitsWhenVisibleOpeningFits()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var surfboard = session.CollectibleBodies
                .OrderBy(item => item.StableInstanceId, StringComparer.Ordinal)
                .First();
            foreach (var otherBody in session.CollectibleBodies)
                if (otherBody != surfboard) otherBody.gameObject.SetActive(false);
            var fixtureDefinition = ConfigureExactBoardFixture(surfboard, session.AperturePosition);
            bindings.contactModifier.SetPhysicalApertureBodies(session.CollectibleBodies);
            session.SetApertureDiameterForValidation(1.00f);
            bindings.contactModifier.ResetDiagnostics();
            Physics.SyncTransforms();

            Assert.That(surfboard.RequiredCaptureDiameter, Is.EqualTo(1.40f).Within(0.0001f));
            Assert.That(surfboard.IsCaptureEligible(session.CaptureDiameter), Is.False);
            var levelOneStartY = surfboard.WorldBounds.center.y;
            for (var frame = 0; frame < 120; frame++)
            {
                yield return new WaitForFixedUpdate();
                AssertFinite(surfboard.Body.position, "bridge body position");
            }

            Assert.That(bindings.contactModifier.ObservedSupportContactCount, Is.GreaterThan(0), "Board produced no support contacts.");
            Assert.That(bindings.contactModifier.IgnoredContactCount, Is.GreaterThan(0), "No inside-aperture support contact was removed.");
            Assert.That(bindings.contactModifier.RetainedContactCount, Is.GreaterThan(0), "No outside-aperture support contact remained active.");
            Assert.That(surfboard.State, Is.EqualTo(CaptureLifecycleState.RimContact));
            Assert.That(surfboard.gameObject.activeSelf, Is.True);
            Assert.That(Mathf.Abs(surfboard.WorldBounds.center.y - levelOneStartY), Is.LessThan(0.05f),
                "Outside contacts failed to hold the 1.40 m board across the 1.00 m aperture.");
            Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);

            var scoreEventsBeforeGrowth = session.ScoreEventCount;
            var growthStart = Time.fixedTime;
            bindings.contactModifier.ResetDiagnostics();
            session.SetApertureDiameterForValidation(1.75f);
            surfboard.Body.WakeUp();
            while (!surfboard.ScoreCommitted && Time.fixedTime - growthStart < 1.5f)
                yield return new WaitForFixedUpdate();

            Assert.That(bindings.contactModifier.IgnoredContactCount, Is.GreaterThan(0),
                "The expanded aperture removed no support contact from the same board.");
            Assert.That(surfboard.ScoreCommitted, Is.True,
                $"The same board did not physically commit after the visible opening exceeded its diagonal; state={surfboard.State}, centerY={surfboard.WorldBounds.center.y:F3}.");
            Assert.That(Time.fixedTime - growthStart, Is.LessThanOrEqualTo(1.5f + Time.fixedDeltaTime));
            Assert.That(session.ScoreEventCount, Is.EqualTo(scoreEventsBeforeGrowth + 1));
            yield return null;
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(surfboard.ValueHalfUnits));
            Assert.That(fixtureDefinition, Is.SameAs(surfboard.Collectible.definition));
        }

        [UnityTest]
        public IEnumerator Ac08_PartialSupportRestoresWhenApertureMovesAwayBeforeCommit()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var body = session.CollectibleBodies
                .OrderBy(item => item.StableInstanceId, StringComparer.Ordinal)
                .First();
            foreach (var otherBody in session.CollectibleBodies)
                if (otherBody != body) otherBody.gameObject.SetActive(false);

            var fixturePosition = new Vector3(0f, 0.12f, -8.5f);
            ConfigureExactSegmentedPlateFixture(body, fixturePosition);
            bindings.contactModifier.SetPhysicalApertureBodies(session.CollectibleBodies);
            session.SetApertureDiameterForValidation(1.00f);
            session.SetAperturePositionForValidation(new Vector2(fixturePosition.x - 1.10f, fixturePosition.z));
            for (var settleStep = 0; settleStep < 8; settleStep++) yield return new WaitForFixedUpdate();
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(body.WorldBounds.size.x, Is.EqualTo(0.60f).Within(0.01f));
            Assert.That(body.transform.lossyScale, Is.EqualTo(Vector3.one));

            var observedScoreEvents = 0;
            Action<RuntimeCollectibleBody, int> scoreHandler = (committedBody, _) =>
            {
                if (committedBody == body) observedScoreEvents++;
            };
            session.ScoreCommitted += scoreHandler;
            bindings.contactModifier.ResetDiagnostics();

            var partialObserved = false;
            var partialTime = -1f;
            var partialApertureX = 0f;
            var partialIgnoredContacts = 0;
            var partialRetainedContacts = 0;
            var minimumCenterY = body.WorldBounds.center.y;
            for (var step = 1; step <= 30 && !partialObserved; step++)
            {
                var apertureX = fixturePosition.x - 1.10f + 0.02f * step;
                session.SetAperturePositionForValidation(new Vector2(apertureX, fixturePosition.z));
                body.Body.WakeUp();
                yield return new WaitForFixedUpdate();
                minimumCenterY = Mathf.Min(minimumCenterY, body.WorldBounds.center.y);
                partialObserved = body.State == CaptureLifecycleState.RimContact &&
                                  bindings.contactModifier.IgnoredContactCount > 0 &&
                                  bindings.contactModifier.RetainedContactCount > 0;
                if (!partialObserved) continue;
                partialTime = Time.fixedTime;
                partialApertureX = apertureX;
                partialIgnoredContacts = bindings.contactModifier.IgnoredContactCount;
                partialRetainedContacts = bindings.contactModifier.RetainedContactCount;
            }

            Assert.That(partialObserved, Is.True, "Fixture never produced simultaneous removed and retained floor support.");
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.RimContact));
            Assert.That(body.ScoreCommitted, Is.False);
            Assert.That(minimumCenterY, Is.GreaterThan(-0.18f), "Body crossed the commit plane before aperture retreat.");

            var outsideFootprintTime = -1f;
            for (var awayStep = 1; awayStep <= 12 && body.State != CaptureLifecycleState.Grounded; awayStep++)
            {
                var apertureX = Mathf.Max(fixturePosition.x - 1.10f, partialApertureX - 0.10f * awayStep);
                session.SetAperturePositionForValidation(new Vector2(apertureX, fixturePosition.z));
                body.Body.WakeUp();
                yield return new WaitForFixedUpdate();
                minimumCenterY = Mathf.Min(minimumCenterY, body.WorldBounds.center.y);
                if (outsideFootprintTime < 0f && Mathf.Abs(apertureX - fixturePosition.x) > 0.80f)
                    outsideFootprintTime = Time.fixedTime;
            }

            Assert.That(outsideFootprintTime, Is.GreaterThanOrEqualTo(partialTime));
            var moveAwaySeconds = outsideFootprintTime - partialTime;
            Assert.That(moveAwaySeconds, Is.LessThanOrEqualTo(0.20f));
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            var groundedSeconds = Time.fixedTime - partialTime;

            bindings.contactModifier.ResetDiagnostics();
            body.Body.WakeUp();
            yield return new WaitForFixedUpdate();
            Assert.That(bindings.contactModifier.ObservedSupportContactCount, Is.GreaterThan(0));
            Assert.That(bindings.contactModifier.RetainedContactCount, Is.GreaterThan(0), "Floor support did not restore after aperture retreat.");
            Assert.That(bindings.contactModifier.IgnoredContactCount, Is.Zero, "A floor contact remained removed after aperture retreat.");

            for (var frame = 0; frame < 30; frame++)
            {
                yield return new WaitForFixedUpdate();
                minimumCenterY = Mathf.Min(minimumCenterY, body.WorldBounds.center.y);
                AssertFinite(body.Body.position, "AC08 restored body position");
                AssertFinite(body.Body.linearVelocity, "AC08 restored body velocity");
            }
            session.ScoreCommitted -= scoreHandler;
            yield return null;
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            Assert.That(body.ScoreCommitted, Is.False);
            Assert.That(body.gameObject.activeSelf, Is.True);
            Assert.That(minimumCenterY, Is.GreaterThan(-0.18f));
            Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);
            Assert.That(session.ScoreEventCount, Is.Zero);
            Assert.That(observedScoreEvents, Is.Zero);
            Debug.Log($"PB RC AC08 METRICS PASS: partialIgnored={partialIgnoredContacts}; partialRetained={partialRetainedContacts}; moveAway={moveAwaySeconds:F3}s; grounded={groundedSeconds:F3}s; restoredRetained={bindings.contactModifier.RetainedContactCount}; restoredIgnored={bindings.contactModifier.IgnoredContactCount}; minCenterY={minimumCenterY:F3}; scoreEvents={observedScoreEvents}");
        }

        [UnityTest]
        public IEnumerator Ac09Ac10_PhysicalValueThreeCommitsPublishExactFractionalSnapshotsOnceThroughCleanup()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var fixtures = session.CollectibleBodies
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Take(3)
                .ToArray();
            Assert.That(fixtures.Length, Is.EqualTo(3));
            foreach (var otherBody in session.CollectibleBodies)
                if (!fixtures.Contains(otherBody)) otherBody.gameObject.SetActive(false);

            var positions = new[]
            {
                new Vector3(-3f, 0.12f, -8.5f),
                new Vector3(0f, 0.12f, -8.5f),
                new Vector3(3f, 0.12f, -8.5f)
            };
            ConfigureExactBoxFixture(fixtures[0], positions[0], 0.50f, 0.50f, "score-baseline", 90);
            ConfigureExactBoxFixture(fixtures[1], positions[1], 0.50f, 0.50f, "score-value-a", 3);
            ConfigureExactBoxFixture(fixtures[2], positions[2], 0.50f, 0.50f, "score-value-b", 3);

            var perBodyCommitEvents = new Dictionary<RuntimeCollectibleBody, int>
            {
                { fixtures[0], 0 }, { fixtures[1], 0 }, { fixtures[2], 0 }
            };
            Action<RuntimeCollectibleBody, int> scoreHandler = (body, value) =>
            {
                if (perBodyCommitEvents.ContainsKey(body)) perBodyCommitEvents[body]++;
            };
            var deliveredSnapshots = new List<GameplaySnapshot>();
            Action<GameplaySnapshot> snapshotHandler = snapshot => deliveredSnapshots.Add(snapshot);
            session.ScoreCommitted += scoreHandler;
            session.SnapshotChanged += snapshotHandler;

            var baselineTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderExactBody(session, bindings.contactModifier, fixtures[0], positions[0], baselineTiming);
            for (var frame = 0; frame < 5 && session.Snapshot.scoreHalfUnits != 90; frame++) yield return null;
            Assert.That(baselineTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(fixtures[0].ScoreCommitted, Is.True);
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(90));
            Assert.That(session.Snapshot.rawScore, Is.EqualTo(45.0f));
            Assert.That(session.Snapshot.displayScore, Is.EqualTo(45));
            yield return ExerciseCommittedBodyThroughDisableEnableAndPool(session, fixtures[0], 90, 1);

            var firstTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderExactBody(session, bindings.contactModifier, fixtures[1], positions[1], firstTiming);
            for (var frame = 0; frame < 5 && session.Snapshot.scoreHalfUnits != 93; frame++) yield return null;
            var firstSnapshot = session.Snapshot;
            Assert.That(firstTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(firstSnapshot.scoreHalfUnits, Is.EqualTo(93));
            Assert.That(firstSnapshot.rawScore, Is.EqualTo(46.5f));
            Assert.That(firstSnapshot.displayScore, Is.EqualTo(46));
            Assert.That(perBodyCommitEvents[fixtures[1]], Is.EqualTo(1));
            yield return ExerciseCommittedBodyThroughDisableEnableAndPool(session, fixtures[1], 93, 2);

            var secondTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderExactBody(session, bindings.contactModifier, fixtures[2], positions[2], secondTiming);
            for (var frame = 0; frame < 5 && session.Snapshot.scoreHalfUnits != 96; frame++) yield return null;
            var secondSnapshot = session.Snapshot;
            Assert.That(secondTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(secondSnapshot.scoreHalfUnits, Is.EqualTo(96));
            Assert.That(secondSnapshot.rawScore, Is.EqualTo(48.0f));
            Assert.That(secondSnapshot.displayScore, Is.EqualTo(48));
            Assert.That(perBodyCommitEvents[fixtures[2]], Is.EqualTo(1));
            yield return ExerciseCommittedBodyThroughDisableEnableAndPool(session, fixtures[2], 96, 3);

            session.ScoreCommitted -= scoreHandler;
            session.SnapshotChanged -= snapshotHandler;
            Assert.That(perBodyCommitEvents.Values, Is.All.EqualTo(1));
            Assert.That(session.ScoreEventCount, Is.EqualTo(3));
            Assert.That(deliveredSnapshots.Any(snapshot => snapshot.scoreHalfUnits == 93 &&
                                                          Mathf.Approximately(snapshot.rawScore, 46.5f) &&
                                                          snapshot.displayScore == 46), Is.True,
                "SnapshotChanged did not deliver the 93-half-unit fractional state.");
            Assert.That(deliveredSnapshots.Any(snapshot => snapshot.scoreHalfUnits == 96 &&
                                                          Mathf.Approximately(snapshot.rawScore, 48f) &&
                                                          snapshot.displayScore == 48), Is.True,
                "SnapshotChanged did not deliver the 96-half-unit integer state.");
            Debug.Log($"PB RC AC09 AC10 METRICS PASS: baselineHalf={90}; baselineRaw={45.0f:F1}; firstHalf={firstSnapshot.scoreHalfUnits}; firstRaw={firstSnapshot.rawScore:F1}; firstDisplay={firstSnapshot.displayScore}; secondHalf={secondSnapshot.scoreHalfUnits}; secondRaw={secondSnapshot.rawScore:F1}; secondDisplay={secondSnapshot.displayScore}; bodyEvents=({perBodyCommitEvents[fixtures[1]]},{perBodyCommitEvents[fixtures[2]]}); totalEvents={session.ScoreEventCount}; firstCommit={firstTiming.CommitSeconds:F3}s; secondCommit={secondTiming.CommitSeconds:F3}s");
        }

        [UnityTest]
        public IEnumerator Ac11_RuntimePhysicalCommitsCrossAllFiveThresholdsOnceWithSynchronizedTweens()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var fixtures = session.CollectibleBodies
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Take(10)
                .ToArray();
            Assert.That(fixtures.Length, Is.EqualTo(10));
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);

            var thresholdHalfUnits = new[] { 60, 150, 270, 420, 600 };
            var preThresholdHalfUnits = new[] { 58, 148, 268, 418, 598 };
            var baselineAdds = new[] { 58, 88, 118, 148, 178 };
            var observedTransitionLevels = new List<int>();
            var observedTransitionScores = new List<int>();
            var lastDeliveredLevel = session.Snapshot.level;
            Action<GameplaySnapshot> snapshotHandler = snapshot =>
            {
                if (snapshot.level == lastDeliveredLevel) return;
                observedTransitionLevels.Add(snapshot.level);
                observedTransitionScores.Add(snapshot.scoreHalfUnits);
                lastDeliveredLevel = snapshot.level;
            };
            session.SnapshotChanged += snapshotHandler;

            var fixturePosition = new Vector3(0f, 0.12f, -8.5f);
            var tweenDurations = new List<float>();
            var tweenDivergences = new List<float>();
            var fixtureIndex = 0;
            for (var transitionIndex = 0; transitionIndex < thresholdHalfUnits.Length; transitionIndex++)
            {
                var baselineBody = fixtures[fixtureIndex++];
                ConfigureExactBoxFixture(baselineBody, fixturePosition, 0.50f, 0.40f,
                    $"growth-pre-{transitionIndex + 2}", baselineAdds[transitionIndex]);
                var baselineTiming = new PhysicalCaptureTiming();
                yield return SweepApertureUnderScoreBodyPreservingDiameter(
                    session, bindings.contactModifier, baselineBody, fixturePosition, baselineTiming);
                for (var frame = 0; frame < 5 && session.Snapshot.scoreHalfUnits != preThresholdHalfUnits[transitionIndex]; frame++)
                    yield return null;
                Assert.That(baselineBody.ScoreCommitted, Is.True);
                Assert.That(baselineTiming.IgnoredContacts, Is.GreaterThan(0));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(preThresholdHalfUnits[transitionIndex]));
                Assert.That(session.Snapshot.level, Is.EqualTo(transitionIndex + 1));

                var transitionBody = fixtures[fixtureIndex++];
                ConfigureExactBoxFixture(transitionBody, fixturePosition, 0.50f, 0.40f,
                    $"growth-cross-{transitionIndex + 2}", 2);
                var transitionTiming = new PhysicalCaptureTiming();
                yield return SweepApertureUnderScoreBodyPreservingDiameter(
                    session, bindings.contactModifier, transitionBody, fixturePosition, transitionTiming);
                var tweenStartedAt = Time.realtimeSinceStartup;
                var maximumDivergence01 = SampleDiameterDivergence01(session, bindings.contactModifier);
                for (var frame = 0; frame < 5 && session.Snapshot.scoreHalfUnits != thresholdHalfUnits[transitionIndex]; frame++)
                    yield return null;
                Assert.That(transitionBody.ScoreCommitted, Is.True);
                Assert.That(transitionTiming.IgnoredContacts, Is.GreaterThan(0));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(thresholdHalfUnits[transitionIndex]));
                Assert.That(session.Snapshot.level, Is.EqualTo(transitionIndex + 2));

                var targetDiameter = GrowthCurve.DiameterForLevel(transitionIndex + 2);
                while (Mathf.Abs(session.VisualDiameter - targetDiameter) > 0.0005f &&
                       Time.realtimeSinceStartup - tweenStartedAt < 0.75f)
                {
                    yield return null;
                    maximumDivergence01 = Mathf.Max(maximumDivergence01,
                        SampleDiameterDivergence01(session, bindings.contactModifier));
                }
                var tweenDuration = Time.realtimeSinceStartup - tweenStartedAt;
                maximumDivergence01 = Mathf.Max(maximumDivergence01,
                    SampleDiameterDivergence01(session, bindings.contactModifier));
                Assert.That(session.VisualDiameter, Is.EqualTo(targetDiameter).Within(0.0005f));
                Assert.That(tweenDuration, Is.InRange(0.20f, 0.60f));
                Assert.That(maximumDivergence01, Is.LessThanOrEqualTo(0.02f));
                tweenDurations.Add(tweenDuration);
                tweenDivergences.Add(maximumDivergence01);
            }

            session.SnapshotChanged -= snapshotHandler;
            CollectionAssert.AreEqual(new[] { 2, 3, 4, 5, 6 }, observedTransitionLevels);
            CollectionAssert.AreEqual(thresholdHalfUnits, observedTransitionScores);
            Assert.That(session.ScoreEventCount, Is.EqualTo(10));
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(600));
            Assert.That(session.Snapshot.rawScore, Is.EqualTo(300f));
            Assert.That(session.Snapshot.level, Is.EqualTo(6));
            for (var frame = 0; frame < 300 && fixtures.Any(body => body.State != CaptureLifecycleState.Pooled); frame++)
                yield return new WaitForFixedUpdate();
            Assert.That(fixtures.All(body => body.State == CaptureLifecycleState.Pooled), Is.True);
            Debug.Log($"PB RC AC11 METRICS PASS: transitions=58+2->60/L2,148+2->150/L3,268+2->270/L4,418+2->420/L5,598+2->600/L6; tweenSeconds=[{string.Join(",", tweenDurations.Select(value => value.ToString("F3")))}]; maxDivergencePct=[{string.Join(",", tweenDivergences.Select(value => (value * 100f).ToString("F3")))}]; transitionCount={observedTransitionLevels.Count}; scoreEvents={session.ScoreEventCount}; finalRaw={session.Snapshot.rawScore:F1}");
        }

        [UnityTest]
        public IEnumerator Ac12_SavedPortraitCameraProjectsAllAuthoredRatiosAndEndpointPixelMasksWithinRebasedBands()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            var camera = bindings.gameplayCamera;
            session.RestartSession();
            yield return null;
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);
            Assert.That(bindings.canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));

            const int fixtureWidth = 360;
            const int fixtureHeight = 640;
            var originalScreenWidth = Screen.width;
            var originalScreenHeight = Screen.height;
            Screen.SetResolution(fixtureWidth, fixtureHeight, false);
            var originalAspect = camera.aspect;
            camera.aspect = fixtureWidth / (float)fixtureHeight;
            bindings.followCamera.SetResponsiveViewportForValidation(fixtureWidth, fixtureHeight);
            var originalOrthoSize = camera.orthographicSize;
            Assert.That(originalOrthoSize, Is.EqualTo(17.5f).Within(0.0001f));
            session.SetAperturePositionForValidation(session.SpawnXZ);
            yield return null;

            var renderers = bindings.aperture.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy &&
                                   IsApertureBodyRenderer(bindings.aperture, renderer))
                .ToArray();
            Assert.That(renderers.Length, Is.GreaterThanOrEqualTo(2));
            var projectedWidths = new List<float>();
            var authoredDiameters = new List<float>();
            for (var level = 1; level <= GrowthCurve.ThresholdHalfUnits.Count; level++)
            {
                var targetDiameter = GrowthCurve.DiameterForLevel(level);
                session.SetApertureDiameterForValidation(targetDiameter);
                Physics.SyncTransforms();
                yield return null;
                var authoredDiameter = session.SavedVisualDiameterForValidation;
                var projectedWidth = MeasureProjectedRendererWidth(camera, renderers, fixtureWidth);
                authoredDiameters.Add(authoredDiameter);
                projectedWidths.Add(projectedWidth);
                Assert.That(authoredDiameter, Is.EqualTo(targetDiameter).Within(targetDiameter * 0.02f));
                Assert.That(camera.orthographicSize, Is.EqualTo(originalOrthoSize).Within(0.0001f));
            }

            var baseProjectedWidth = projectedWidths[0];
            for (var index = 0; index < GrowthCurve.DiameterRatios.Count; index++)
            {
                var projectedRatio = projectedWidths[index] / baseProjectedWidth;
                Assert.That(projectedRatio, Is.EqualTo(GrowthCurve.DiameterRatios[index] / GrowthCurve.DiameterRatios[0])
                    .Within(GrowthCurve.DiameterRatios[index] * 0.02f));
            }

            var evidenceDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".codex-tmp", "rc80-phase2a"));
            Directory.CreateDirectory(evidenceDirectory);
            session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(1));
            yield return null;
            var l1MaskPath = Path.Combine(evidenceDirectory, "ac12-aperture-mask-l1-360x640.png");
            var l1PixelWidth = CaptureApertureMaskWidth(camera, bindings.aperture, fixtureWidth, fixtureHeight, l1MaskPath);
            session.SetApertureDiameterForValidation(GrowthCurve.DiameterForLevel(GrowthCurve.ThresholdHalfUnits.Count));
            yield return null;
            var l6MaskPath = Path.Combine(evidenceDirectory, "ac12-aperture-mask-l6-360x640.png");
            var l6PixelWidth = CaptureApertureMaskWidth(camera, bindings.aperture, fixtureWidth, fixtureHeight, l6MaskPath);
            Debug.Log($"PB RC AC12 MASK PRECHECK: projectedL1={projectedWidths[0]:F2}; projectedL6={projectedWidths[5]:F2}; " +
                      $"maskL1={l1PixelWidth}px; maskL6={l6PixelWidth}px");
            Assert.That(l1PixelWidth, Is.InRange(32, 40));
            Assert.That(l6PixelWidth, Is.InRange(130, 141));
            Assert.That(Mathf.Abs(l1PixelWidth - projectedWidths[0]), Is.LessThanOrEqualTo(3f));
            Assert.That(Mathf.Abs(l6PixelWidth - projectedWidths[5]), Is.LessThanOrEqualTo(3f));
            Assert.That(camera.orthographicSize, Is.EqualTo(originalOrthoSize).Within(0.0001f));
            Screen.SetResolution(originalScreenWidth, originalScreenHeight, false);
            bindings.followCamera.ClearResponsiveViewportForValidation();
            camera.aspect = originalAspect;
            Debug.Log($"PB RC AC12 METRICS PASS: authoredDiameters=[{string.Join(",", authoredDiameters.Select(value => value.ToString("F3")))}]; projectedWidths360=[{string.Join(",", projectedWidths.Select(value => value.ToString("F2")))}]; maskL1={l1PixelWidth}px; maskL6={l6PixelWidth}px; fixtureOrtho={originalOrthoSize:F3}; restoredRuntimeOrtho={camera.orthographicSize:F3}; masks=({l1MaskPath},{l6MaskPath})");
        }

        [UnityTest]
        public IEnumerator Ac13_ExactMassImpulseRatioAndCollectibleCollisionDepenetrateWithinTwoSolverSteps()
        {
            yield return LoadRc();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var fixtures = session.CollectibleBodies
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Take(4)
                .ToArray();
            Assert.That(fixtures.Length, Is.EqualTo(4));
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);

            var massOne = fixtures[0];
            var massFour = fixtures[1];
            ConfigureExactBoxFixture(massOne, new Vector3(-6f, 3f, 5f), 1f, 1f, "mass-one");
            ConfigureExactBoxFixture(massFour, new Vector3(0f, 3f, 5f), 1f, 1f, "mass-four");
            ConfigureFreeCollisionBody(massOne, 1f);
            ConfigureFreeCollisionBody(massFour, 4f);
            var massOneCollider = massOne.GetComponentsInChildren<Collider>().Single(collider => collider.enabled);
            var massFourCollider = massFour.GetComponentsInChildren<Collider>().Single(collider => collider.enabled);
            Assert.That(Vector3.Distance(massOneCollider.bounds.size, massFourCollider.bounds.size),
                Is.LessThanOrEqualTo(0.0001f));
            Assert.That(massOne.Body.linearDamping, Is.EqualTo(massFour.Body.linearDamping));
            Assert.That(massOne.Body.angularDamping, Is.EqualTo(massFour.Body.angularDamping));
            Assert.That(massOne.gameObject.layer, Is.EqualTo(massFour.gameObject.layer));

            var massOneBefore = massOne.Body.linearVelocity;
            var massFourBefore = massFour.Body.linearVelocity;
            var sharedImpulse = new Vector3(4f, 0f, 0f);
            massOne.Body.AddForce(sharedImpulse, ForceMode.Impulse);
            massFour.Body.AddForce(sharedImpulse, ForceMode.Impulse);
            yield return new WaitForFixedUpdate();
            var massOneDeltaV = (massOne.Body.linearVelocity - massOneBefore).magnitude;
            var massFourDeltaV = (massFour.Body.linearVelocity - massFourBefore).magnitude;
            var velocityChangeRatio = massOneDeltaV / massFourDeltaV;
            Assert.That(velocityChangeRatio, Is.InRange(4f * 0.85f, 4f * 1.15f));

            var collisionA = fixtures[2];
            var collisionB = fixtures[3];
            ConfigureExactBoxFixture(collisionA, new Vector3(-0.40f, 3f, 0f), 1f, 1f, "collision-a");
            ConfigureExactBoxFixture(collisionB, new Vector3(0.40f, 3f, 0f), 1f, 1f, "collision-b");
            ConfigureFreeCollisionBody(collisionA, 1f);
            ConfigureFreeCollisionBody(collisionB, 1f);
            var colliderA = collisionA.GetComponentsInChildren<Collider>().Single(collider => collider.enabled);
            var colliderB = collisionB.GetComponentsInChildren<Collider>().Single(collider => collider.enabled);
            var probeA = collisionA.gameObject.AddComponent<ReleaseCandidateCollisionProbe>();
            var probeB = collisionB.gameObject.AddComponent<ReleaseCandidateCollisionProbe>();
            Physics.SyncTransforms();
            Assert.That(Physics.GetIgnoreLayerCollision(collisionA.gameObject.layer, collisionB.gameObject.layer), Is.False);
            Assert.That(Physics.GetIgnoreCollision(colliderA, colliderB), Is.False);
            var initiallyOverlapping = Physics.ComputePenetration(
                colliderA, colliderA.transform.position, colliderA.transform.rotation,
                colliderB, colliderB.transform.position, colliderB.transform.rotation,
                out _, out var initialPenetration);
            Assert.That(initiallyOverlapping, Is.True);
            Assert.That(initialPenetration, Is.GreaterThan(0.05f));
            var initialSeparation = Vector3.Distance(collisionA.Body.position, collisionB.Body.position);
            collisionA.Body.WakeUp();
            collisionB.Body.WakeUp();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var stillOverlapping = Physics.ComputePenetration(
                colliderA, colliderA.transform.position, colliderA.transform.rotation,
                colliderB, colliderB.transform.position, colliderB.transform.rotation,
                out _, out var residualPenetration);
            if (!stillOverlapping) residualPenetration = 0f;
            var finalSeparation = Vector3.Distance(collisionA.Body.position, collisionB.Body.position);
            Assert.That(probeA.CollisionCallbackCount + probeB.CollisionCallbackCount, Is.GreaterThan(0),
                "No collectible-to-collectible collision callback was observed.");
            Assert.That(probeA.ContactPointCount + probeB.ContactPointCount, Is.GreaterThan(0));
            Assert.That(finalSeparation, Is.GreaterThan(initialSeparation), "Collision solver produced no separating response.");
            Assert.That(residualPenetration, Is.LessThan(0.05f));
            foreach (var body in fixtures)
            {
                AssertFinite(body.Body.position, "AC13 body position");
                AssertFinite(body.Body.linearVelocity, "AC13 body velocity");
                AssertFinite(body.Body.angularVelocity, "AC13 body angular velocity");
            }
            Assert.That(session.ScoreEventCount, Is.Zero);
            Debug.Log($"PB RC AC13 METRICS PASS: mass1DeltaV={massOneDeltaV:F4}mps; mass4DeltaV={massFourDeltaV:F4}mps; ratio={velocityChangeRatio:F3}; initialPenetration={initialPenetration:F4}m; residualAfter2={residualPenetration:F4}m; separationDelta={finalSeparation - initialSeparation:F4}m; collisionCallbacks={probeA.CollisionCallbackCount + probeB.CollisionCallbackCount}; contactPoints={probeA.ContactPointCount + probeB.ContactPointCount}");
        }

        [UnityTest]
        public IEnumerator Ac14_DeterministicThirtyBodyCrowdAndTwoLayerStackUsesPhysicalSweepAndExactLedger()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();

            var fixtures = session.CollectibleBodies
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Take(30)
                .ToArray();
            Assert.That(fixtures.Length, Is.EqualTo(30));
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);

            const float supportTop = 0.12f;
            const float uprightFootprint = 0.46f;
            const float uprightHeight = 0.82f;
            var crowdRowZ = new[] { -0.95f, -0.30f, 0.30f, 0.95f };
            var configuredPositions = new Dictionary<RuntimeCollectibleBody, Vector3>();
            for (var index = 0; index < 24; index++)
            {
                var column = index % 6;
                var row = index / 6;
                var outerRow = row == 0 || row == 3;
                var position = new Vector3(-3.0f + column * 1.2f, supportTop, crowdRowZ[row]);
                ConfigureAc14BoxFixture(fixtures[index], position,
                    outerRow ? 0.80f : uprightFootprint,
                    outerRow ? 1.20f : uprightHeight,
                    $"upright-{index + 1:00}");
                configuredPositions.Add(fixtures[index], position);
            }

            const float stackFootprint = 0.56f;
            const float stackHeight = 0.40f;
            for (var index = 0; index < 6; index++)
            {
                var layer = index / 3;
                var column = index % 3;
                var position = new Vector3(-1.2f + column * 1.2f, supportTop + layer * stackHeight, 1.80f);
                ConfigureAc14BoxFixture(fixtures[24 + index], position, stackFootprint, stackHeight,
                    $"stack-layer-{layer + 1}-body-{column + 1}");
                configuredPositions.Add(fixtures[24 + index], position);
            }

            Physics.SyncTransforms();
            for (var settleStep = 0; settleStep < 30; settleStep++) yield return new WaitForFixedUpdate();
            var baselinePositions = fixtures.ToDictionary(body => body, body => body.Body.position);
            var baselineRotations = fixtures.ToDictionary(body => body, body => body.Body.rotation);
            var uprightAtSweepStart = fixtures.Take(24)
                .Count(body => Quaternion.Angle(Quaternion.identity, body.Body.rotation) <= 2f);
            var uniqueStableIds = fixtures.Select(body => body.StableInstanceId).Distinct(StringComparer.Ordinal).Count();
            var oneBodyRoots = fixtures.Count(body =>
                body.GetComponentsInChildren<Rigidbody>(true).Length == 1 &&
                body.GetComponent<Rigidbody>() == body.Body &&
                body.transform.localScale == Vector3.one);

            var eventCountsById = new Dictionary<string, int>(StringComparer.Ordinal);
            var eventValuesById = new Dictionary<string, int>(StringComparer.Ordinal);
            Action<RuntimeCollectibleBody, int> scoreHandler = (body, valueHalfUnits) =>
            {
                eventCountsById.TryGetValue(body.StableInstanceId, out var priorCount);
                eventCountsById[body.StableInstanceId] = priorCount + 1;
                eventValuesById[body.StableInstanceId] = valueHalfUnits;
            };
            session.ScoreCommitted += scoreHandler;

            session.SetApertureDiameterForValidation(GrowthCurve.BaseDiameter);
            session.SetAperturePositionForValidation(new Vector2(-4f, 0f));
            bindings.contactModifier.ResetDiagnostics();
            yield return new WaitForFixedUpdate();
            const int sweepSteps = 400;
            for (var step = 0; step <= sweepSteps; step++)
            {
                var x = Mathf.Lerp(-4f, 4f, step / (float)sweepSteps);
                session.SetAperturePositionForValidation(new Vector2(x, 0f));
                foreach (var body in fixtures)
                    if (body.gameObject.activeSelf) body.Body.WakeUp();
                yield return new WaitForFixedUpdate();
            }

            for (var postSweepStep = 0; postSweepStep < 300; postSweepStep++)
                yield return new WaitForFixedUpdate();
            session.ScoreCommitted -= scoreHandler;

            var committedBodies = fixtures.Where(body => body.ScoreCommitted).ToArray();
            var committedIds = new HashSet<string>(
                committedBodies.Select(body => body.StableInstanceId), StringComparer.Ordinal);
            var disturbedBodies = fixtures
                .Where(body => !body.ScoreCommitted)
                .Where(body => Vector3.Distance(baselinePositions[body], body.Body.position) >= 0.10f ||
                               Quaternion.Angle(baselineRotations[body], body.Body.rotation) >= 5f)
                .ToArray();
            const float cleanupPlane = supportTop - 1.50f;
            var activeBelowCleanup = fixtures
                .Where(body => body.gameObject.activeSelf && body.State != CaptureLifecycleState.Pooled &&
                               body.WorldBounds.max.y < cleanupPlane)
                .ToArray();
            var duplicateEventCount = eventCountsById.Values.Sum(count => Mathf.Max(0, count - 1));
            var exactUniqueCommittedSum = committedIds.Sum(id => eventValuesById.TryGetValue(id, out var value) ? value : 0);
            var eventOnlyIds = eventCountsById.Keys.Where(id => !committedIds.Contains(id)).ToArray();
            var committedWithoutEventIds = committedIds.Where(id => !eventCountsById.ContainsKey(id)).ToArray();
            var stackBottomAverageY = fixtures.Skip(24).Take(3).Average(body => configuredPositions[body].y);
            var stackTopAverageY = fixtures.Skip(27).Take(3).Average(body => configuredPositions[body].y);

            Debug.Log(
                $"PB RC AC14 BASELINE METRICS: committed={committedBodies.Length}; disturbedNonCommitted={disturbedBodies.Length}; " +
                $"scoreHalfUnits={session.Snapshot.scoreHalfUnits}; exactUniqueSum={exactUniqueCommittedSum}; " +
                $"scoreEvents={session.ScoreEventCount}; uniqueEventIds={eventCountsById.Count}; duplicateEvents={duplicateEventCount}; " +
                $"activeBelowCleanup={activeBelowCleanup.Length}; uprightAtStart={uprightAtSweepStart}/24; uniqueStableIds={uniqueStableIds}/30; " +
                $"singleRootRigidbodies={oneBodyRoots}/30; configuredStackLayerDelta={stackTopAverageY - stackBottomAverageY:F3}m; " +
                $"ignoredSupportContacts={bindings.contactModifier.IgnoredContactCount}; retainedSupportContacts={bindings.contactModifier.RetainedContactCount}; " +
                $"committedIds=[{string.Join(",", committedIds.OrderBy(id => id, StringComparer.Ordinal))}]; " +
                $"disturbedIds=[{string.Join(",", disturbedBodies.Select(body => body.StableInstanceId).OrderBy(id => id, StringComparer.Ordinal))}]; " +
                $"belowIds=[{string.Join(",", activeBelowCleanup.Select(body => body.StableInstanceId).OrderBy(id => id, StringComparer.Ordinal))}]");

            Assert.That(uniqueStableIds, Is.EqualTo(30));
            Assert.That(oneBodyRoots, Is.EqualTo(30));
            Assert.That(uprightAtSweepStart, Is.EqualTo(24));
            Assert.That(stackTopAverageY - stackBottomAverageY, Is.EqualTo(stackHeight).Within(0.001f));
            Assert.That(committedBodies.Length, Is.GreaterThanOrEqualTo(8));
            Assert.That(disturbedBodies.Length, Is.GreaterThanOrEqualTo(5),
                "The smaller visible opening must still physically disturb several non-committed neighbours.");
            Assert.That(eventOnlyIds, Is.Empty);
            Assert.That(committedWithoutEventIds, Is.Empty);
            Assert.That(duplicateEventCount, Is.Zero);
            Assert.That(session.ScoreEventCount, Is.EqualTo(eventCountsById.Count));
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(exactUniqueCommittedSum));
            Assert.That(activeBelowCleanup, Is.Empty);
            foreach (var body in fixtures)
            {
                AssertFinite(body.Body.position, "AC14 body position");
                AssertFinite(body.Body.linearVelocity, "AC14 body velocity");
                AssertFinite(body.Body.angularVelocity, "AC14 body angular velocity");
            }
        }

        [UnityTest]
        public IEnumerator Ac15_SavedP0GhostPolicyLetsEquivalentL5AndL6ActorsOverlapForTwoSecondsWithoutInteraction()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);

            var savedActor = bindings.aperture;
            var savedActorBody = savedActor.GetComponent<Rigidbody>();
            var defaultLayer = LayerMask.NameToLayer("Default");
            Assert.That(PolarityArenaSession.P0GhostActorPhysicsPolicy,
                Is.EqualTo("ColliderlessKinematicDefaultLayer"));
            Assert.That(session.UsesP0GhostActorPhysicsPolicy, Is.True);
            Assert.That(savedActorBody, Is.Not.Null);
            Assert.That(savedActorBody.isKinematic, Is.True);
            Assert.That(savedActorBody.useGravity, Is.False);
            Assert.That(savedActor.gameObject.layer, Is.EqualTo(defaultLayer));
            Assert.That(savedActor.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(1));
            Assert.That(savedActor.GetComponentsInChildren<Collider>(true), Is.Empty);

            var overlapPosition = new Vector3(0f, 2f, 6f);
            var ghostL5 = UnityEngine.Object.Instantiate(savedActor.gameObject, overlapPosition, Quaternion.identity);
            var ghostL6 = UnityEngine.Object.Instantiate(savedActor.gameObject, overlapPosition, Quaternion.identity);
            ghostL5.name = "PB_TEST_AC15_GhostActor_L5";
            ghostL6.name = "PB_TEST_AC15_GhostActor_L6";
            var l5Ratio = GrowthCurve.DiameterForLevel(5) / GrowthCurve.BaseDiameter;
            var l6Ratio = GrowthCurve.DiameterForLevel(6) / GrowthCurve.BaseDiameter;
            ghostL5.transform.localScale = Vector3.one * l5Ratio;
            ghostL6.transform.localScale = Vector3.one * l6Ratio;
            var ghostL5Body = ghostL5.GetComponent<Rigidbody>();
            var ghostL6Body = ghostL6.GetComponent<Rigidbody>();
            ghostL5Body.position = overlapPosition;
            ghostL6Body.position = overlapPosition;
            var probeL5 = ghostL5.AddComponent<ReleaseCandidateCollisionProbe>();
            var probeL6 = ghostL6.AddComponent<ReleaseCandidateCollisionProbe>();
            Physics.SyncTransforms();
            yield return null;

            var l5RenderedDiameter = MeasureHorizontalRendererDiameter(ghostL5);
            var l6RenderedDiameter = MeasureHorizontalRendererDiameter(ghostL6);
            Assert.That(l5RenderedDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(5))
                .Within(GrowthCurve.DiameterForLevel(5) * 0.02f));
            Assert.That(l6RenderedDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(6))
                .Within(GrowthCurve.DiameterForLevel(6) * 0.02f));
            Assert.That(ghostL5.layer, Is.EqualTo(savedActor.gameObject.layer));
            Assert.That(ghostL6.layer, Is.EqualTo(savedActor.gameObject.layer));
            Assert.That(Physics.GetIgnoreLayerCollision(defaultLayer, defaultLayer), Is.False,
                "P0 ghosting must come from the saved colliderless actor contract, not an ad hoc ignored test layer.");
            Assert.That(ghostL5.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(ghostL6.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(ghostL5.GetComponentsInChildren<Rigidbody>(true).Single(), Is.SameAs(ghostL5Body));
            Assert.That(ghostL6.GetComponentsInChildren<Rigidbody>(true).Single(), Is.SameAs(ghostL6Body));
            Assert.That(ghostL5.GetComponentInChildren<RuntimeCollectibleBody>(true), Is.Null);
            Assert.That(ghostL6.GetComponentInChildren<RuntimeCollectibleBody>(true), Is.Null);

            var l5InstanceId = ghostL5.GetInstanceID();
            var l6InstanceId = ghostL6.GetInstanceID();
            var scoreBefore = session.Snapshot.scoreHalfUnits;
            var scoreEventsBefore = session.ScoreEventCount;
            var maximumSeparation = 0f;
            var maximumLinearSpeed = 0f;
            var maximumAngularSpeed = 0f;
            var startFixedTime = Time.fixedTime;
            const int overlapSteps = 120;
            for (var step = 0; step < overlapSteps; step++)
            {
                yield return new WaitForFixedUpdate();
                maximumSeparation = Mathf.Max(maximumSeparation,
                    Vector3.Distance(ghostL5Body.position, ghostL6Body.position));
                maximumLinearSpeed = Mathf.Max(maximumLinearSpeed,
                    ghostL5Body.linearVelocity.magnitude, ghostL6Body.linearVelocity.magnitude);
                maximumAngularSpeed = Mathf.Max(maximumAngularSpeed,
                    ghostL5Body.angularVelocity.magnitude, ghostL6Body.angularVelocity.magnitude);
                AssertFinite(ghostL5Body.position, "AC15 L5 position");
                AssertFinite(ghostL6Body.position, "AC15 L6 position");
                AssertFinite(ghostL5Body.linearVelocity, "AC15 L5 velocity");
                AssertFinite(ghostL6Body.linearVelocity, "AC15 L6 velocity");
            }
            var overlapSeconds = Time.fixedTime - startFixedTime;

            Assert.That(overlapSeconds, Is.EqualTo(2f).Within(Time.fixedDeltaTime * 0.1f));
            Assert.That(maximumSeparation, Is.LessThanOrEqualTo(0.001f));
            Assert.That(maximumLinearSpeed, Is.LessThanOrEqualTo(0.001f));
            Assert.That(maximumAngularSpeed, Is.LessThanOrEqualTo(0.001f));
            Assert.That(probeL5.CollisionCallbackCount + probeL6.CollisionCallbackCount, Is.Zero);
            Assert.That(probeL5.ContactPointCount + probeL6.ContactPointCount, Is.Zero);
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(scoreBefore));
            Assert.That(session.ScoreEventCount, Is.EqualTo(scoreEventsBefore));
            Assert.That(session.ActiveBodyCount, Is.Zero);
            Assert.That(ghostL5, Is.Not.Null);
            Assert.That(ghostL6, Is.Not.Null);
            Assert.That(ghostL5.GetInstanceID(), Is.EqualTo(l5InstanceId));
            Assert.That(ghostL6.GetInstanceID(), Is.EqualTo(l6InstanceId));
            Assert.That(ghostL5.activeSelf, Is.True);
            Assert.That(ghostL6.activeSelf, Is.True);

            Debug.Log(
                $"PB RC AC15 METRICS PASS: policy={PolarityArenaSession.P0GhostActorPhysicsPolicy}; layer={LayerMask.LayerToName(defaultLayer)}({defaultLayer}); " +
                $"colliders=(0,0); rigidbodies=(1,1); renderedDiameters=({l5RenderedDiameter:F3},{l6RenderedDiameter:F3})m; " +
                $"overlap={overlapSeconds:F3}s; maxSeparation={maximumSeparation:F6}m; maxLinearSpeed={maximumLinearSpeed:F6}mps; " +
                $"maxAngularSpeed={maximumAngularSpeed:F6}radps; collisionCallbacks={probeL5.CollisionCallbackCount + probeL6.CollisionCallbackCount}; " +
                $"scoreDelta={session.Snapshot.scoreHalfUnits - scoreBefore}; bothActive=true; instanceIds=({l5InstanceId},{l6InstanceId})");
            UnityEngine.Object.Destroy(ghostL5);
            UnityEngine.Object.Destroy(ghostL6);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Ac16_OneDirtyStateRestartRestoresAllSavedBodiesAndContactCircleExactly()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            var scene = SceneManager.GetActiveScene();
            session.RestartSession();
            yield return new WaitForFixedUpdate();

            var bodies = session.CollectibleBodies
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .ToArray();
            Assert.That(bodies.Length, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            var bodyInstanceIds = bodies.Select(body => body.GetInstanceID()).ToArray();
            var stableIds = bodies.Select(body => body.StableInstanceId).ToArray();
            var spawnPositions = bodies.ToDictionary(body => body, body => body.SpawnPosition);
            var spawnRotations = bodies.ToDictionary(body => body, body => body.SpawnRotation);
            var pooledBody = bodies[0];
            var committedVisibleBody = bodies[1];
            var tippedBody = bodies[2];

            var pooledFixturePosition = new Vector3(-2f, 0.12f, -8.5f);
            ConfigureExactBoxFixture(pooledBody, pooledFixturePosition, 0.50f, 0.50f,
                "ac16-pooled", 59);
            var pooledTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderScoreBodyPreservingDiameter(
                session, bindings.contactModifier, pooledBody, pooledFixturePosition, pooledTiming);
            for (var step = 0; step < 180 && pooledBody.State != CaptureLifecycleState.Pooled; step++)
                yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(pooledTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(pooledBody.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            Assert.That(pooledBody.gameObject.activeSelf, Is.False);
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(59));

            var tippedFixturePosition = new Vector3(6f, 0.12f, -8.5f);
            ConfigureExactBoxFixture(tippedBody, tippedFixturePosition, 0.45f, 1.20f,
                "ac16-tipped", 1);
            for (var settleStep = 0; settleStep < 4; settleStep++) yield return new WaitForFixedUpdate();
            tippedBody.Body.AddForceAtPosition(
                new Vector3(1.2f, 0f, 0f),
                tippedBody.WorldBounds.center + Vector3.up * 0.45f,
                ForceMode.Impulse);
            var tippedAngle = 0f;
            for (var step = 0; step < 90 && tippedAngle < 10f; step++)
            {
                yield return new WaitForFixedUpdate();
                tippedAngle = Quaternion.Angle(Quaternion.identity, tippedBody.Body.rotation);
            }
            Assert.That(tippedBody.gameObject.activeSelf, Is.True);
            Assert.That(tippedBody.ScoreCommitted, Is.False);
            Assert.That(tippedAngle, Is.GreaterThanOrEqualTo(5f));

            var visibleFixturePosition = new Vector3(2f, 0.12f, -8.5f);
            ConfigureExactBoxFixture(committedVisibleBody, visibleFixturePosition, 0.50f, 0.50f,
                "ac16-committed-visible", 2);
            var visibleTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderScoreBodyPreservingDiameter(
                session, bindings.contactModifier, committedVisibleBody, visibleFixturePosition, visibleTiming);
            var growthObservationStart = Time.realtimeSinceStartup;
            while (session.VisualDiameter <= GrowthCurve.DiameterForLevel(1) + 0.01f &&
                   Time.realtimeSinceStartup - growthObservationStart < 0.20f)
                yield return null;

            Assert.That(visibleTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(committedVisibleBody.State, Is.EqualTo(CaptureLifecycleState.CaptureCommitted));
            Assert.That(committedVisibleBody.gameObject.activeSelf, Is.True);
            Assert.That(pooledBody.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            Assert.That(tippedBody.gameObject.activeSelf, Is.True);
            Assert.That(tippedBody.ScoreCommitted, Is.False);
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(61));
            Assert.That(session.Snapshot.level, Is.EqualTo(2));
            Assert.That(session.VisualDiameter, Is.GreaterThan(GrowthCurve.DiameterForLevel(1) + 0.01f));
            Assert.That(session.ActiveGrowthTweenCount, Is.EqualTo(1));
            Assert.That(bindings.contactModifier.IgnoredContactCount, Is.GreaterThan(0));

            var dirtyScore = session.Snapshot.scoreHalfUnits;
            var dirtyVisualDiameter = session.VisualDiameter;
            var dirtyIgnoredContacts = bindings.contactModifier.IgnoredContactCount;
            var dirtyActiveCount = session.ActiveBodyCount;
            var sceneObjectsBeforeRestart = SceneObjectCount(scene);
            var sceneComponentsBeforeRestart = SceneComponentCount(scene);
            var hudBindOperationsBeforeRestart = bindings.hud.BindOperationCount;
            var hudListenerSlotsBeforeRestart = bindings.hud.ListenerSlotCount;
            var contactSubscriptionsBeforeRestart = bindings.contactModifier.ActiveSubscriptionCount;

            session.RestartSession();
            Physics.SyncTransforms();

            var maximumBodyPositionError = 0f;
            var maximumTransformPositionError = 0f;
            var maximumBodyRotationError = 0f;
            var maximumTransformRotationError = 0f;
            var maximumLinearSpeed = 0f;
            var maximumAngularSpeed = 0f;
            foreach (var body in bodies)
            {
                maximumBodyPositionError = Mathf.Max(maximumBodyPositionError,
                    Vector3.Distance(body.Body.position, spawnPositions[body]));
                maximumTransformPositionError = Mathf.Max(maximumTransformPositionError,
                    Vector3.Distance(body.transform.position, spawnPositions[body]));
                maximumBodyRotationError = Mathf.Max(maximumBodyRotationError,
                    Quaternion.Angle(body.Body.rotation, spawnRotations[body]));
                maximumTransformRotationError = Mathf.Max(maximumTransformRotationError,
                    Quaternion.Angle(body.transform.rotation, spawnRotations[body]));
                maximumLinearSpeed = Mathf.Max(maximumLinearSpeed, body.Body.linearVelocity.magnitude);
                maximumAngularSpeed = Mathf.Max(maximumAngularSpeed, body.Body.angularVelocity.magnitude);
            }
            var contactCenterXZError = Vector2.Distance(
                new Vector2(bindings.contactModifier.ContactCircleCenter.x, bindings.contactModifier.ContactCircleCenter.z),
                session.SpawnXZ);
            var contactRadiusError = Mathf.Abs(
                bindings.contactModifier.ContactCircleRadius - ApertureVisualContract.OuterRadius);
            var sceneObjectsAfterRestart = SceneObjectCount(scene);
            var sceneComponentsAfterRestart = SceneComponentCount(scene);

            Debug.Log(
                $"PB RC AC16 ONE-RESTART METRICS: preparedScore={dirtyScore}; preparedVisualDiameter={dirtyVisualDiameter:F4}m; " +
                $"preparedStates=(visible:{committedVisibleBody.StableInstanceId},tipped:{tippedBody.StableInstanceId}/{tippedAngle:F2}deg,pooled:{pooledBody.StableInstanceId}); " +
                $"preparedActive={dirtyActiveCount}; preparedIgnoredContacts={dirtyIgnoredContacts}; restoredScore={session.Snapshot.scoreHalfUnits}; " +
                $"restoredLevel={session.Snapshot.level}; active={session.ActiveBodyCount}; pooled={session.PooledBodyCount}; " +
                $"maxBodyPositionError={maximumBodyPositionError:F7}m; maxTransformPositionError={maximumTransformPositionError:F7}m; " +
                $"maxBodyRotationError={maximumBodyRotationError:F5}deg; maxTransformRotationError={maximumTransformRotationError:F5}deg; " +
                $"maxLinearSpeed={maximumLinearSpeed:F7}mps; maxAngularSpeed={maximumAngularSpeed:F7}radps; " +
                $"contactCenterError={contactCenterXZError:F7}m; contactRadiusError={contactRadiusError:F7}m; " +
                $"contactDiagnostics=({bindings.contactModifier.ObservedSupportContactCount},{bindings.contactModifier.IgnoredContactCount},{bindings.contactModifier.RetainedContactCount}); " +
                $"objects={sceneObjectsBeforeRestart}->{sceneObjectsAfterRestart}; components={sceneComponentsBeforeRestart}->{sceneComponentsAfterRestart}; " +
                $"registeredBodies={session.CollectibleBodies.Count}; scoreEvents={session.ScoreEventCount}; activeGrowthTweens={session.ActiveGrowthTweenCount}");

            Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);
            Assert.That(session.Snapshot.rawScore, Is.Zero);
            Assert.That(session.Snapshot.level, Is.EqualTo(1));
            Assert.That(session.VisualDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(1)).Within(0.0001f));
            Assert.That(session.CaptureDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(1)).Within(0.0001f));
            Assert.That(session.ActiveGrowthTweenCount, Is.Zero);
            Assert.That(session.ActiveBodyCount, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            Assert.That(session.PooledBodyCount, Is.Zero);
            Assert.That(bodies.All(body => body.gameObject.activeSelf), Is.True);
            Assert.That(bodies.All(body => body.State == CaptureLifecycleState.Grounded && !body.ScoreCommitted), Is.True);
            Assert.That(maximumBodyPositionError, Is.LessThanOrEqualTo(0.001f));
            Assert.That(maximumTransformPositionError, Is.LessThanOrEqualTo(0.001f));
            Assert.That(maximumBodyRotationError, Is.LessThanOrEqualTo(0.1f));
            Assert.That(maximumTransformRotationError, Is.LessThanOrEqualTo(0.1f));
            Assert.That(maximumLinearSpeed, Is.LessThan(0.001f));
            Assert.That(maximumAngularSpeed, Is.LessThan(0.001f));
            Assert.That(contactCenterXZError, Is.LessThanOrEqualTo(0.001f));
            Assert.That(contactRadiusError, Is.LessThanOrEqualTo(0.001f));
            Assert.That(bindings.contactModifier.ObservedSupportContactCount, Is.Zero);
            Assert.That(bindings.contactModifier.IgnoredContactCount, Is.Zero);
            Assert.That(bindings.contactModifier.RetainedContactCount, Is.Zero);
            Assert.That(bindings.contactModifier.SupportCollider.hasModifiableContacts, Is.True);
            Assert.That(bindings.contactModifier.ActiveSubscriptionCount, Is.EqualTo(contactSubscriptionsBeforeRestart));
            Assert.That(bindings.hud.BindOperationCount, Is.EqualTo(hudBindOperationsBeforeRestart));
            Assert.That(bindings.hud.ListenerSlotCount, Is.EqualTo(hudListenerSlotsBeforeRestart));
            Assert.That(session.ScoreEventCount, Is.Zero);
            Assert.That(session.CollectibleBodies.Count, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
            CollectionAssert.AreEquivalent(bodyInstanceIds, session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray());
            CollectionAssert.AreEquivalent(stableIds, session.CollectibleBodies.Select(body => body.StableInstanceId).ToArray());
            Assert.That(sceneObjectsAfterRestart, Is.EqualTo(sceneObjectsBeforeRestart));
            Assert.That(sceneComponentsAfterRestart, Is.EqualTo(sceneComponentsBeforeRestart));
        }

        [UnityTest]
        public IEnumerator Ac16_TenDirtyRestartsDoNotAccumulateRuntimeStateObjectsListenersOrTweens()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            var scene = SceneManager.GetActiveScene();
            session.RestartSession();
            yield return new WaitForFixedUpdate();

            var bodiesInSavedOrder = session.CollectibleBodies.ToArray();
            var baselineBodyInstanceIds = bodiesInSavedOrder.Select(body => body.GetInstanceID()).ToArray();
            var baselineStableIds = bodiesInSavedOrder.Select(body => body.StableInstanceId).ToArray();
            var spawnPositions = bodiesInSavedOrder.ToDictionary(body => body, body => body.SpawnPosition);
            var spawnRotations = bodiesInSavedOrder.ToDictionary(body => body, body => body.SpawnRotation);
            var scoreBody = bodiesInSavedOrder[0];
            var tippedBody = bodiesInSavedOrder[1];
            var scoreFixturePosition = new Vector3(-2f, 0.12f, -8.5f);
            var tippedFixturePosition = new Vector3(6f, 0.12f, -8.5f);
            ConfigureExactBoxFixture(scoreBody, scoreFixturePosition, 0.50f, 0.50f,
                "ac16-loop-score", 60);
            ConfigureExactBoxFixture(tippedBody, tippedFixturePosition, 0.45f, 1.20f,
                "ac16-loop-tipped", 1);

            var baselineSceneObjects = SceneObjectCount(scene);
            var baselineSceneComponents = SceneComponentCount(scene);
            var baselineHudBindOperations = bindings.hud.BindOperationCount;
            var baselineHudListenerSlots = bindings.hud.ListenerSlotCount;
            var baselineSnapshotSubscribers = session.SnapshotSubscriberCount;
            var baselineScoreSubscribers = session.ScoreSubscriberCount;
            var baselineContactSubscriptions = bindings.contactModifier.ActiveSubscriptionCount;
            var coroutineFactoryCount = typeof(PolarityArenaSession)
                .GetMethods(System.Reflection.BindingFlags.Instance |
                            System.Reflection.BindingFlags.Public |
                            System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.DeclaredOnly)
                .Count(method => typeof(IEnumerator).IsAssignableFrom(method.ReturnType));
            Assert.That(coroutineFactoryCount, Is.Zero);

            var objectCounts = new List<int>();
            var componentCounts = new List<int>();
            var activeCounts = new List<int>();
            var hudBindCounts = new List<int>();
            var hudListenerCounts = new List<int>();
            var snapshotSubscriberCounts = new List<int>();
            var scoreSubscriberCounts = new List<int>();
            var contactSubscriptionCounts = new List<int>();
            var coroutineCounts = new List<int>();
            var tweenCounts = new List<int>();
            var scoreEventCounts = new List<int>();
            var positionErrors = new List<float>();
            var rotationErrors = new List<float>();
            var linearSpeeds = new List<float>();
            var angularSpeeds = new List<float>();
            var contactCenterErrors = new List<float>();
            var contactRadiusErrors = new List<float>();
            var preparedPooledCycles = new List<int>();

            for (var cycle = 0; cycle < 10; cycle++)
            {
                var timing = new PhysicalCaptureTiming();
                yield return SweepApertureUnderScoreBodyPreservingDiameter(
                    session, bindings.contactModifier, scoreBody, scoreFixturePosition, timing);
                for (var frame = 0; frame < 5 && session.Snapshot.scoreHalfUnits != 60; frame++)
                    yield return null;
                Assert.That(timing.IgnoredContacts, Is.GreaterThan(0));
                Assert.That(scoreBody.ScoreCommitted, Is.True);
                Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(60));
                Assert.That(session.Snapshot.level, Is.EqualTo(2));
                Assert.That(session.ScoreEventCount, Is.EqualTo(1));

                var poolThisCycle = cycle % 3 == 0;
                if (poolThisCycle)
                {
                    for (var step = 0; step < 180 && scoreBody.State != CaptureLifecycleState.Pooled; step++)
                        yield return new WaitForFixedUpdate();
                    Assert.That(scoreBody.State, Is.EqualTo(CaptureLifecycleState.Pooled));
                    Assert.That(scoreBody.gameObject.activeSelf, Is.False);
                    preparedPooledCycles.Add(cycle + 1);
                }
                else
                {
                    Assert.That(scoreBody.State, Is.EqualTo(CaptureLifecycleState.CaptureCommitted));
                    Assert.That(scoreBody.gameObject.activeSelf, Is.True);
                }

                if (!tippedBody.gameObject.activeSelf) tippedBody.gameObject.SetActive(true);
                var dirtyRotation = Quaternion.Euler(20f + cycle, cycle * 7f, 15f);
                var dirtyPosition = tippedFixturePosition + new Vector3(0.05f * cycle, 0.35f, 0.03f * cycle);
                tippedBody.transform.SetPositionAndRotation(dirtyPosition, dirtyRotation);
                tippedBody.Body.position = dirtyPosition;
                tippedBody.Body.rotation = dirtyRotation;
                tippedBody.Body.isKinematic = false;
                tippedBody.Body.useGravity = true;
                tippedBody.Body.linearVelocity = new Vector3(1f + cycle * 0.1f, -0.25f, 0.4f);
                tippedBody.Body.angularVelocity = new Vector3(0.5f, 0.25f + cycle * 0.02f, -0.35f);
                tippedBody.Body.WakeUp();
                Physics.SyncTransforms();
                Assert.That(Quaternion.Angle(tippedBody.Body.rotation, spawnRotations[tippedBody]), Is.GreaterThan(5f));
                Assert.That(tippedBody.Body.linearVelocity.magnitude, Is.GreaterThan(0.5f));
                Assert.That(tippedBody.gameObject.activeSelf, Is.True);
                Assert.That(tippedBody.ScoreCommitted, Is.False);
                Assert.That(bindings.contactModifier.IgnoredContactCount, Is.GreaterThan(0));
                Assert.That(session.ActiveGrowthTweenCount == 1 || session.VisualDiameter > GrowthCurve.DiameterForLevel(1),
                    Is.True);

                if (cycle % 2 == 1) session.Pause();
                Assert.That(SceneObjectCount(scene), Is.EqualTo(baselineSceneObjects));
                Assert.That(SceneComponentCount(scene), Is.EqualTo(baselineSceneComponents));

                session.RestartSession();
                Physics.SyncTransforms();

                var maximumPositionError = 0f;
                var maximumRotationError = 0f;
                var maximumLinearSpeed = 0f;
                var maximumAngularSpeed = 0f;
                foreach (var body in bodiesInSavedOrder)
                {
                    maximumPositionError = Mathf.Max(maximumPositionError,
                        Vector3.Distance(body.Body.position, spawnPositions[body]),
                        Vector3.Distance(body.transform.position, spawnPositions[body]));
                    maximumRotationError = Mathf.Max(maximumRotationError,
                        Quaternion.Angle(body.Body.rotation, spawnRotations[body]),
                        Quaternion.Angle(body.transform.rotation, spawnRotations[body]));
                    maximumLinearSpeed = Mathf.Max(maximumLinearSpeed, body.Body.linearVelocity.magnitude);
                    maximumAngularSpeed = Mathf.Max(maximumAngularSpeed, body.Body.angularVelocity.magnitude);
                }
                var contactCenterError = Vector2.Distance(
                    new Vector2(bindings.contactModifier.ContactCircleCenter.x,
                        bindings.contactModifier.ContactCircleCenter.z),
                    session.SpawnXZ);
                var contactRadiusError = Mathf.Abs(
                    bindings.contactModifier.ContactCircleRadius - ApertureVisualContract.OuterRadius);

                var objectCount = SceneObjectCount(scene);
                var componentCount = SceneComponentCount(scene);
                objectCounts.Add(objectCount);
                componentCounts.Add(componentCount);
                activeCounts.Add(session.ActiveBodyCount);
                hudBindCounts.Add(bindings.hud.BindOperationCount);
                hudListenerCounts.Add(bindings.hud.ListenerSlotCount);
                snapshotSubscriberCounts.Add(session.SnapshotSubscriberCount);
                scoreSubscriberCounts.Add(session.ScoreSubscriberCount);
                contactSubscriptionCounts.Add(bindings.contactModifier.ActiveSubscriptionCount);
                coroutineCounts.Add(session.ActiveSessionCoroutineCount);
                tweenCounts.Add(session.ActiveGrowthTweenCount);
                scoreEventCounts.Add(session.ScoreEventCount);
                positionErrors.Add(maximumPositionError);
                rotationErrors.Add(maximumRotationError);
                linearSpeeds.Add(maximumLinearSpeed);
                angularSpeeds.Add(maximumAngularSpeed);
                contactCenterErrors.Add(contactCenterError);
                contactRadiusErrors.Add(contactRadiusError);

                Debug.Log(
                    $"PB RC AC16 LOOP CYCLE {cycle + 1:00}: pooledPrepared={poolThisCycle}; objects={objectCount}; components={componentCount}; " +
                    $"active={session.ActiveBodyCount}; score={session.Snapshot.scoreHalfUnits}/L{session.Snapshot.level}; " +
                    $"positionError={maximumPositionError:F7}m; rotationError={maximumRotationError:F5}deg; " +
                    $"linearSpeed={maximumLinearSpeed:F7}mps; angularSpeed={maximumAngularSpeed:F7}radps; " +
                    $"contactError=({contactCenterError:F7},{contactRadiusError:F7}); diagnostics=({bindings.contactModifier.ObservedSupportContactCount},{bindings.contactModifier.IgnoredContactCount},{bindings.contactModifier.RetainedContactCount}); " +
                    $"hud=({bindings.hud.BindOperationCount},{bindings.hud.ListenerSlotCount}); subscribers=({session.SnapshotSubscriberCount},{session.ScoreSubscriberCount}); " +
                    $"contactSubscriptions={bindings.contactModifier.ActiveSubscriptionCount}; coroutines={session.ActiveSessionCoroutineCount}; tweens={session.ActiveGrowthTweenCount}; scoreEvents={session.ScoreEventCount}");

                Assert.That(Time.timeScale, Is.EqualTo(1f));
                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Playing));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);
                Assert.That(session.Snapshot.level, Is.EqualTo(1));
                Assert.That(session.VisualDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(1)).Within(0.0001f));
                Assert.That(session.CaptureDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(1)).Within(0.0001f));
                Assert.That(session.ActiveBodyCount, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
                Assert.That(session.PooledBodyCount, Is.Zero);
                Assert.That(maximumPositionError, Is.LessThanOrEqualTo(0.001f));
                Assert.That(maximumRotationError, Is.LessThanOrEqualTo(0.1f));
                Assert.That(maximumLinearSpeed, Is.LessThan(0.001f));
                Assert.That(maximumAngularSpeed, Is.LessThan(0.001f));
                Assert.That(contactCenterError, Is.LessThanOrEqualTo(0.001f));
                Assert.That(contactRadiusError, Is.LessThanOrEqualTo(0.001f));
                Assert.That(bindings.contactModifier.ObservedSupportContactCount, Is.Zero);
                Assert.That(bindings.contactModifier.IgnoredContactCount, Is.Zero);
                Assert.That(bindings.contactModifier.RetainedContactCount, Is.Zero);
                Assert.That(bindings.contactModifier.SupportCollider.hasModifiableContacts, Is.True);
                Assert.That(objectCount, Is.EqualTo(baselineSceneObjects));
                Assert.That(componentCount, Is.EqualTo(baselineSceneComponents));
                Assert.That(bindings.hud.BindOperationCount, Is.EqualTo(baselineHudBindOperations));
                Assert.That(bindings.hud.ListenerSlotCount, Is.EqualTo(baselineHudListenerSlots));
                Assert.That(session.SnapshotSubscriberCount, Is.EqualTo(baselineSnapshotSubscribers));
                Assert.That(session.ScoreSubscriberCount, Is.EqualTo(baselineScoreSubscribers));
                Assert.That(bindings.contactModifier.ActiveSubscriptionCount, Is.EqualTo(2));
                Assert.That(bindings.contactModifier.ActiveSubscriptionCount, Is.EqualTo(baselineContactSubscriptions));
                Assert.That(session.ActiveSessionCoroutineCount, Is.Zero);
                Assert.That(session.ActiveGrowthTweenCount, Is.Zero);
                Assert.That(session.ScoreEventCount, Is.Zero);
                Assert.That(session.CollectibleBodies.Count, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
                CollectionAssert.AreEqual(baselineBodyInstanceIds,
                    session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray());
                CollectionAssert.AreEqual(baselineStableIds,
                    session.CollectibleBodies.Select(body => body.StableInstanceId).ToArray());
                Assert.That(bodiesInSavedOrder.All(body => body.gameObject.activeSelf &&
                                                          body.State == CaptureLifecycleState.Grounded &&
                                                          !body.ScoreCommitted), Is.True);
            }

            Debug.Log(
                $"PB RC AC16 TEN-RESTART METRICS PASS: pooledCycles=[{string.Join(",", preparedPooledCycles)}]; " +
                $"objects=[{string.Join(",", objectCounts)}]; components=[{string.Join(",", componentCounts)}]; " +
                $"active=[{string.Join(",", activeCounts)}]; hudBind=[{string.Join(",", hudBindCounts)}]; hudListeners=[{string.Join(",", hudListenerCounts)}]; " +
                $"snapshotSubscribers=[{string.Join(",", snapshotSubscriberCounts)}]; scoreSubscribers=[{string.Join(",", scoreSubscriberCounts)}]; " +
                $"contactSubscriptions=[{string.Join(",", contactSubscriptionCounts)}]; coroutines=[{string.Join(",", coroutineCounts)}]; tweens=[{string.Join(",", tweenCounts)}]; " +
                $"scoreEvents=[{string.Join(",", scoreEventCounts)}]; maxPositionError={positionErrors.Max():F7}m; maxRotationError={rotationErrors.Max():F5}deg; " +
                $"maxLinearSpeed={linearSpeeds.Max():F7}mps; maxAngularSpeed={angularSpeeds.Max():F7}radps; " +
                $"maxContactCenterError={contactCenterErrors.Max():F7}m; maxContactRadiusError={contactRadiusErrors.Max():F7}m; coroutineFactories={coroutineFactoryCount}");
        }

        [UnityTest]
        public IEnumerator Ac17_EveryPublishedRuntimeSnapshotIsExactSequentialAndAppliedByHudInTheSameFrame()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            var hud = bindings.hud;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var fixtures = session.CollectibleBodies
                .OrderBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Take(2)
                .ToArray();
            foreach (var body in session.CollectibleBodies)
                if (!fixtures.Contains(body)) body.gameObject.SetActive(false);
            var positions = new[]
            {
                new Vector3(-2f, 0.12f, -8.5f),
                new Vector3(2f, 0.12f, -8.5f)
            };
            ConfigureExactBoxFixture(fixtures[0], positions[0], 0.50f, 0.50f,
                "ac17-value-three", 3);
            ConfigureExactBoxFixture(fixtures[1], positions[1], 0.50f, 0.50f,
                "ac17-threshold-remainder", 57);

            var startRevision = session.SnapshotRevision;
            var startHudApplyCount = hud.SnapshotApplyCount;
            var revisions = new List<int>();
            var publishedFrames = new List<int>();
            var hudFrames = new List<int>();
            var samples = new List<GameplaySnapshot>();
            var coherenceMismatchCount = 0;
            var hudTextMismatchCount = 0;
            Action<GameplaySnapshot> handler = published =>
            {
                var revision = session.SnapshotRevision;
                revisions.Add(revision);
                publishedFrames.Add(session.LastPublishedFrame);
                hudFrames.Add(hud.LastAppliedSnapshotFrame);
                samples.Add(published);
                if (!SnapshotsMatchExactly(published, session.Snapshot) ||
                    !SnapshotsMatchExactly(published, hud.LastAppliedSnapshot) ||
                    hud.LastAppliedSnapshotRevision != revision ||
                    session.LastPublishedFrame != Time.frameCount ||
                    hud.LastAppliedSnapshotFrame != Time.frameCount)
                    coherenceMismatchCount++;
                var expectedScoreText = published.displayScore.ToString("N0", CultureInfo.InvariantCulture);
                var expectedLevelText = "L" + published.level.ToString(CultureInfo.InvariantCulture);
                if (hud.ScoreValue.text != expectedScoreText || hud.LevelValue.text != expectedLevelText ||
                    Mathf.Abs(hud.ProgressFillAmount - published.levelProgress01) > 0.0001f)
                    hudTextMismatchCount++;
            };
            session.SnapshotChanged += handler;

            yield return null;
            var firstTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderScoreBodyPreservingDiameter(
                session, bindings.contactModifier, fixtures[0], positions[0], firstTiming);
            for (var frame = 0; frame < 8 && !samples.Any(sample => sample.scoreHalfUnits == 3); frame++)
                yield return null;
            var secondTiming = new PhysicalCaptureTiming();
            yield return SweepApertureUnderScoreBodyPreservingDiameter(
                session, bindings.contactModifier, fixtures[1], positions[1], secondTiming);
            for (var frame = 0; frame < 8 && !samples.Any(sample => sample.scoreHalfUnits == 60); frame++)
                yield return null;
            var tweenDeadline = Time.realtimeSinceStartup + 0.75f;
            while (session.ActiveGrowthTweenCount > 0 && Time.realtimeSinceStartup < tweenDeadline)
                yield return null;
            session.SnapshotChanged -= handler;

            var revisionGapCount = 0;
            for (var index = 0; index < revisions.Count; index++)
            {
                var expectedRevision = startRevision + index + 1;
                if (revisions[index] != expectedRevision) revisionGapCount++;
            }
            var fieldInvariantMismatchCount = 0;
            foreach (var sample in samples)
            {
                if (sample.scoreHalfUnits < 0 ||
                    Mathf.Abs(sample.rawScore - sample.scoreHalfUnits * 0.5f) > 0.0001f ||
                    sample.displayScore != sample.scoreHalfUnits / 2 ||
                    sample.level != GrowthCurve.LevelFor(sample.scoreHalfUnits) ||
                    Mathf.Abs(sample.levelProgress01 - GrowthCurve.Progress01(sample.scoreHalfUnits)) > 0.0001f ||
                    sample.visualDiameter <= 0f || sample.captureDiameter <= 0f ||
                    !float.IsFinite(sample.visualDiameter) || !float.IsFinite(sample.captureDiameter) ||
                    Mathf.Abs(sample.visualDiameter - sample.captureDiameter) > 0.0001f)
                    fieldInvariantMismatchCount++;
            }
            var scoreThreeSamples = samples.Where(sample => sample.scoreHalfUnits == 3).ToArray();
            var thresholdSamples = samples.Where(sample => sample.scoreHalfUnits == 60).ToArray();
            var distinctTweenDiameters = thresholdSamples
                .Select(sample => Mathf.RoundToInt(sample.visualDiameter * 10000f))
                .Distinct()
                .Count();

            Assert.That(firstTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(secondTiming.IgnoredContacts, Is.GreaterThan(0));
            Assert.That(session.ScoreEventCount, Is.EqualTo(2));
            Assert.That(samples.Count, Is.GreaterThan(10));
            Assert.That(revisionGapCount, Is.Zero);
            Assert.That(coherenceMismatchCount, Is.Zero);
            Assert.That(hudTextMismatchCount, Is.Zero);
            Assert.That(fieldInvariantMismatchCount, Is.Zero);
            Assert.That(hud.SnapshotApplyCount - startHudApplyCount, Is.EqualTo(samples.Count));
            Assert.That(revisions.Last(), Is.EqualTo(session.SnapshotRevision));
            Assert.That(hud.LastAppliedSnapshotRevision, Is.EqualTo(session.SnapshotRevision));
            Assert.That(scoreThreeSamples, Is.Not.Empty);
            Assert.That(scoreThreeSamples.All(sample =>
                Mathf.Approximately(sample.rawScore, 1.5f) &&
                sample.displayScore == 1 &&
                sample.level == 1 &&
                Mathf.Approximately(sample.levelProgress01, 0.05f)), Is.True);
            Assert.That(thresholdSamples, Is.Not.Empty);
            Assert.That(thresholdSamples.All(sample =>
                Mathf.Approximately(sample.rawScore, 30f) &&
                sample.displayScore == 30 &&
                sample.level == 2 &&
                Mathf.Approximately(sample.levelProgress01, 0f)), Is.True);
            Assert.That(distinctTweenDiameters, Is.GreaterThan(2));
            Assert.That(session.VisualDiameter, Is.EqualTo(GrowthCurve.DiameterForLevel(2)).Within(0.0005f));

            Debug.Log(
                $"PB RC AC17 PLAY METRICS PASS: publishedUpdates={samples.Count}; revisions={revisions.First()}..{revisions.Last()}; " +
                $"revisionGaps={revisionGapCount}; coherenceMismatches={coherenceMismatchCount}; hudTextMismatches={hudTextMismatchCount}; " +
                $"fieldInvariantMismatches={fieldInvariantMismatchCount}; sameFramePairs={publishedFrames.Zip(hudFrames, (published, applied) => published == applied).Count(equal => equal)}/{samples.Count}; " +
                $"score3Samples={scoreThreeSamples.Length}; score30Samples={thresholdSamples.Length}; distinctTweenDiameters={distinctTweenDiameters}; " +
                $"final=(half:{session.Snapshot.scoreHalfUnits},raw:{session.Snapshot.rawScore:F1},display:{session.Snapshot.displayScore},level:{session.Snapshot.level},progress:{session.Snapshot.levelProgress01:F3},visual:{session.Snapshot.visualDiameter:F4},capture:{session.Snapshot.captureDiameter:F4}); " +
                $"hudApplyDelta={hud.SnapshotApplyCount - startHudApplyCount}; physicalContacts=({firstTiming.IgnoredContacts},{secondTiming.IgnoredContacts})");
        }

        [UnityTest]
        public IEnumerator SessionRestartSmoke_TenCyclesDoNotAccumulateObjectsListenersOrState()
        {
            yield return LoadRc();
            var bindings = Bindings();
            var session = bindings.session;
            var scene = SceneManager.GetActiveScene();
            var baselineObjects = SceneObjectCount(scene);
            var baselineBodyIds = session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray();
            var baselineBindOperations = bindings.hud.BindOperationCount;
            Assert.That(baselineBindOperations, Is.EqualTo(1));
            Assert.That(bindings.hud.ListenerSlotCount, Is.EqualTo(6));
            Assert.That(bindings.contactModifier.ActiveSubscriptionCount, Is.EqualTo(2));

            for (var cycle = 0; cycle < 10; cycle++)
            {
                session.Pause();
                Assert.That(Time.timeScale, Is.Zero);
                Assert.That(bindings.hud.PausedPanel.activeSelf, Is.True);
                yield return null;
                session.Resume();
                Assert.That(Time.timeScale, Is.EqualTo(1f));
                session.ShowResultForReview();
                Assert.That(bindings.hud.ResultPanel.activeSelf, Is.True);
                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Result));
                session.RestartSession();
                yield return new WaitForFixedUpdate();

                Assert.That(session.PresentationState, Is.EqualTo(ArenaPresentationState.Playing));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.Zero);
                Assert.That(session.ScoreEventCount, Is.Zero);
                Assert.That(session.ActiveBodyCount, Is.EqualTo(PolarityArenaSession.ProductionCollectibleBodyCount));
                Assert.That(session.PooledBodyCount, Is.Zero);
                Assert.That(session.AperturePosition.x, Is.EqualTo(session.SpawnXZ.x).Within(0.001f));
                Assert.That(session.AperturePosition.z, Is.EqualTo(session.SpawnXZ.y).Within(0.001f));
                Assert.That(SceneObjectCount(scene), Is.EqualTo(baselineObjects));
                CollectionAssert.AreEqual(baselineBodyIds, session.CollectibleBodies.Select(body => body.GetInstanceID()).ToArray());
                Assert.That(bindings.hud.BindOperationCount, Is.EqualTo(baselineBindOperations));
                Assert.That(bindings.hud.ListenerSlotCount, Is.EqualTo(6));
                Assert.That(bindings.contactModifier.ActiveSubscriptionCount, Is.EqualTo(2));
                Assert.That(session.CollectibleBodies.All(body => IsFinite(body.Body.position) && IsFinite(body.Body.linearVelocity)), Is.True);
            }
        }

        [UnityTest]
        public IEnumerator SavedBodyStressSmoke_RealSavedBodyFixturesRemainFiniteAt231And295SemanticBodies()
        {
            yield return LoadRc();
            var session = Bindings().session;
            session.RestartSession();
            yield return new WaitForFixedUpdate();
            var stressRoot = new GameObject("PB_TEST_RuntimeStressBodies");
            var templates = session.CollectibleBodies
                .Where(body => body.Body != null &&
                               body.GetComponentsInChildren<MeshRenderer>(true).Length == 1 &&
                               body.GetComponentsInChildren<MeshFilter>(true)
                                   .Any(filter => filter.sharedMesh != null))
                .OrderBy(body => body.GetComponentsInChildren<MeshFilter>(true)
                    .Where(filter => filter.sharedMesh != null)
                    .Sum(filter => filter.sharedMesh.vertexCount))
                .ThenBy(body => body.StableInstanceId, StringComparer.Ordinal)
                .Take(3)
                .ToArray();
            Assert.That(templates, Is.Not.Empty,
                "No saved project-owned single-renderer body is available as a stress template.");
            var clones = new List<RuntimeCollectibleBody>(80);
            CreateStressBodies(stressRoot.transform, templates, clones, 16, 0);
            var normalSemanticBodyCount = PolarityArenaSession.ProductionCollectibleBodyCount + 16;
            var stressSemanticBodyCount = PolarityArenaSession.ProductionCollectibleBodyCount + 80;
            Assert.That(session.CollectibleBodies.Count + clones.Count, Is.EqualTo(normalSemanticBodyCount));
            for (var frame = 0; frame < 120; frame++) yield return new WaitForFixedUpdate();
            AssertStressBodiesFinite(clones, normalSemanticBodyCount);

            CreateStressBodies(stressRoot.transform, templates, clones, 64, 16);
            Assert.That(session.CollectibleBodies.Count + clones.Count, Is.EqualTo(stressSemanticBodyCount));
            var stableCloneCount = stressRoot.GetComponentsInChildren<RuntimeCollectibleBody>(true).Length;
            for (var frame = 0; frame < 300; frame++) yield return new WaitForFixedUpdate();
            AssertStressBodiesFinite(clones, stressSemanticBodyCount);
            Assert.That(stressRoot.GetComponentsInChildren<RuntimeCollectibleBody>(true).Length, Is.EqualTo(stableCloneCount),
                "Stress fixture grew objects during simulation.");
            UnityEngine.Object.Destroy(stressRoot);
            yield return null;
        }

        private static IEnumerator LoadRc()
        {
            Time.timeScale = 1f;
            var load = SceneManager.LoadSceneAsync("PolarityArena_RC", LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null);
            while (!load.isDone) yield return null;
            yield return null;
            var bindings = Bindings();
            bindings.ValidateOrThrow();
            Assert.That(Time.fixedDeltaTime, Is.EqualTo(1f / 60f).Within(0.000001f));
        }

        private static ArenaSceneBindings Bindings()
        {
            var scene = SceneManager.GetActiveScene();
            Assert.That(scene.name, Is.EqualTo("PolarityArena_RC"));
            return scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
        }

        private static string ButtonCopy(Button button)
        {
            Assert.That(button, Is.Not.Null);
            var label = button.GetComponentInChildren<Text>(true);
            Assert.That(label, Is.Not.Null, button.name + " requires a saved text label.");
            return label.text;
        }

        private static void PlaceOverAperture(RuntimeCollectibleBody body, Vector3 aperturePosition, float heightAboveSupport)
        {
            if (!body.gameObject.activeSelf) body.gameObject.SetActive(true);
            var position = new Vector3(aperturePosition.x, 0.12f + heightAboveSupport, aperturePosition.z);
            body.transform.SetPositionAndRotation(position, body.SpawnRotation);
            body.Body.position = position;
            body.Body.rotation = body.SpawnRotation;
            body.Body.linearVelocity = Vector3.zero;
            body.Body.angularVelocity = Vector3.zero;
            body.Body.WakeUp();
            Physics.SyncTransforms();
        }

        private static CollectibleDefinitionAsset ConfigureExactBoardFixture(RuntimeCollectibleBody body, Vector3 aperturePosition)
        {
            foreach (var existingCollider in body.GetComponentsInChildren<Collider>(true)) existingCollider.enabled = false;

            const int segmentCount = 5;
            const float boardLength = 1.40f;
            const float boardHeight = 0.12f;
            const float boardWidth = 0.25f;
            var segmentLength = boardLength / segmentCount;
            for (var index = 0; index < segmentCount; index++)
            {
                var segment = new GameObject($"PB_TEST_AC07_ContactSegment_{index + 1:00}");
                segment.layer = body.gameObject.layer;
                segment.transform.SetParent(body.transform, false);
                segment.transform.localPosition = new Vector3(-boardLength * 0.5f + segmentLength * (index + 0.5f), boardHeight * 0.5f, 0f);
                var collider = segment.AddComponent<BoxCollider>();
                collider.size = new Vector3(segmentLength, boardHeight, boardWidth);
            }

            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            definition.name = "PB_TEST_AC07_ExactBoardDefinition";
            definition.stableId = "test-ac07-exact-board";
            definition.normalizedDimensions = new Vector3(boardLength, boardHeight, boardWidth);
            definition.mass = 1f;
            definition.value = 2;
            definition.semanticRole = "AC07 exact physical bridge fixture";
            body.Collectible.definition = definition;
            body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, body.Body, body.Collectible);
            body.transform.localScale = Vector3.one;
            body.transform.SetPositionAndRotation(new Vector3(aperturePosition.x, 0.12f, aperturePosition.z), Quaternion.identity);
            body.Body.position = body.transform.position;
            body.Body.rotation = Quaternion.identity;
            body.Body.mass = 1f;
            body.Body.linearVelocity = Vector3.zero;
            body.Body.angularVelocity = Vector3.zero;
            body.Body.WakeUp();
            return definition;
        }

        private static CollectibleDefinitionAsset ConfigureExactCylinderFixture(
            RuntimeCollectibleBody body,
            Vector3 position,
            float footprint,
            float height,
            float mass)
        {
            foreach (var existingCollider in body.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(existingCollider);

            var primitive = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            primitive.SetActive(false);
            var cylinderMesh = primitive.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(primitive);

            var colliderRoot = new GameObject("PB_TEST_AC05_ExactCylinderCollider");
            colliderRoot.layer = body.gameObject.layer;
            colliderRoot.transform.SetParent(body.transform, false);
            colliderRoot.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
            colliderRoot.transform.localScale = new Vector3(footprint, height * 0.5f, footprint);
            var cylinderCollider = colliderRoot.AddComponent<MeshCollider>();
            cylinderCollider.sharedMesh = cylinderMesh;
            cylinderCollider.convex = true;

            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            definition.name = "PB_TEST_AC05_ExactCylinderDefinition";
            definition.stableId = "test-ac05-exact-cylinder";
            definition.normalizedDimensions = new Vector3(footprint, height, footprint);
            definition.mass = mass;
            definition.value = 2;
            definition.semanticRole = "AC05 exact physical cylinder fixture";
            body.Collectible.definition = definition;
            body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, body.Body, body.Collectible);
            body.transform.localScale = Vector3.one;
            body.transform.SetPositionAndRotation(position, Quaternion.identity);
            body.Body.position = position;
            body.Body.rotation = Quaternion.identity;
            body.Body.mass = mass;
            body.Body.useGravity = true;
            body.Body.isKinematic = false;
            body.Body.constraints = RigidbodyConstraints.None;
            body.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.Body.interpolation = RigidbodyInterpolation.None;
            body.Body.linearVelocity = Vector3.zero;
            body.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            body.Body.ResetCenterOfMass();
            body.Body.ResetInertiaTensor();
            body.Body.WakeUp();
            body.ValidateOrThrow();
            return definition;
        }

        private static CollectibleDefinitionAsset ConfigureExactSegmentedPlateFixture(
            RuntimeCollectibleBody body,
            Vector3 position)
        {
            foreach (var existingCollider in body.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(existingCollider);

            const int segmentCount = 5;
            const float length = 0.60f;
            const float height = 0.18f;
            const float width = 0.20f;
            var segmentLength = length / segmentCount;
            for (var index = 0; index < segmentCount; index++)
            {
                var segment = new GameObject($"PB_TEST_AC08_ContactSegment_{index + 1:00}");
                segment.layer = body.gameObject.layer;
                segment.transform.SetParent(body.transform, false);
                segment.transform.localPosition = new Vector3(-length * 0.5f + segmentLength * (index + 0.5f), height * 0.5f, 0f);
                var collider = segment.AddComponent<BoxCollider>();
                collider.size = new Vector3(segmentLength, height, width);
            }

            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            definition.name = "PB_TEST_AC08_SegmentedPlateDefinition";
            definition.stableId = "test-ac08-segmented-plate";
            definition.normalizedDimensions = new Vector3(length, height, width);
            definition.mass = 1f;
            definition.value = 2;
            definition.semanticRole = "AC08 reversible partial-support fixture";
            body.Collectible.definition = definition;
            body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, body.Body, body.Collectible);
            ResetExactFixturePose(body, position);
            body.ValidateOrThrow();
            return definition;
        }

        private sealed class PhysicalCaptureTiming
        {
            public float FallingSeconds = -1f;
            public float CommitSeconds = -1f;
            public int IgnoredContacts;
        }

        private sealed class MotorTrialMetrics
        {
            public int ResponseStep = -1;
            public float SteadySpeed;
            public float ResidualSpeedAtQuarterSecond;
        }

        private static IEnumerator RunMotorTrial(
            PolarityArenaSession session,
            Vector2 origin,
            Vector2 intent,
            MotorTrialMetrics metrics)
        {
            session.ClearMoveIntentOverride();
            session.SetAperturePositionForValidation(origin);
            var previousPosition = session.AperturePosition;
            var steadyWindowStart = previousPosition;
            session.SetMoveIntentOverride(intent);
            for (var step = 1; step <= 40; step++)
            {
                yield return new WaitForFixedUpdate();
                var position = session.AperturePosition;
                var stepSpeed = Vector3.Distance(position, previousPosition) / Time.fixedDeltaTime;
                if (metrics.ResponseStep < 0 && stepSpeed > 0.001f) metrics.ResponseStep = step;
                if (step == 30) steadyWindowStart = position;
                if (step == 40)
                    metrics.SteadySpeed = Vector3.Distance(steadyWindowStart, position) / (10f * Time.fixedDeltaTime);
                previousPosition = position;
            }

            session.ClearMoveIntentOverride();
            for (var step = 1; step <= 15; step++)
            {
                previousPosition = session.AperturePosition;
                yield return new WaitForFixedUpdate();
                var position = session.AperturePosition;
                if (step == 15)
                    metrics.ResidualSpeedAtQuarterSecond = Vector3.Distance(previousPosition, position) / Time.fixedDeltaTime;
            }
        }

        private static CollectibleDefinitionAsset ConfigureExactBoxFixture(
            RuntimeCollectibleBody body,
            Vector3 position,
            float footprint,
            float height,
            string fixtureName,
            int valueHalfUnits = 2)
        {
            foreach (var existingCollider in body.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(existingCollider);

            var colliderRoot = new GameObject($"PB_TEST_AC06_{fixtureName}_BoxCollider");
            colliderRoot.layer = body.gameObject.layer;
            colliderRoot.transform.SetParent(body.transform, false);
            colliderRoot.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
            var boxCollider = colliderRoot.AddComponent<BoxCollider>();
            boxCollider.size = new Vector3(footprint, height, footprint);

            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            definition.name = $"PB_TEST_AC06_{fixtureName}_Definition";
            definition.stableId = $"test-ac06-{fixtureName}";
            definition.normalizedDimensions = new Vector3(footprint, height, footprint);
            definition.mass = 1f;
            definition.value = valueHalfUnits;
            definition.semanticRole = $"AC06 exact {fixtureName} primitive fixture";
            body.Collectible.definition = definition;
            body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, body.Body, body.Collectible);
            ResetExactFixturePose(body, position);
            body.ValidateOrThrow();
            return definition;
        }

        private static IEnumerator ExerciseCommittedBodyThroughDisableEnableAndPool(
            PolarityArenaSession session,
            RuntimeCollectibleBody body,
            int expectedScoreHalfUnits,
            int expectedTotalEvents)
        {
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.CaptureCommitted));
            Assert.That(body.gameObject.activeSelf, Is.True);
            Assert.That(body.WorldBounds.max.y, Is.GreaterThan(-1.38f), "Body was already past cleanup visibility when commit was observed.");
            for (var callback = 0; callback < 2; callback++)
            {
                yield return new WaitForFixedUpdate();
                Assert.That(session.ScoreEventCount, Is.EqualTo(expectedTotalEvents));
                Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(expectedScoreHalfUnits));
            }

            body.gameObject.SetActive(false);
            yield return null;
            Assert.That(session.ScoreEventCount, Is.EqualTo(expectedTotalEvents));
            body.gameObject.SetActive(true);
            body.Body.WakeUp();
            for (var frame = 0; frame < 180 && body.State != CaptureLifecycleState.Pooled; frame++)
            {
                yield return new WaitForFixedUpdate();
                Assert.That(session.ScoreEventCount, Is.EqualTo(expectedTotalEvents));
            }
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Pooled));
            Assert.That(body.gameObject.activeSelf, Is.False);
            Assert.That(session.Snapshot.scoreHalfUnits, Is.EqualTo(expectedScoreHalfUnits));
            Assert.That(session.ScoreEventCount, Is.EqualTo(expectedTotalEvents));
        }

        private static IEnumerator SweepApertureUnderExactBody(
            PolarityArenaSession session,
            ApertureContactModifier contactModifier,
            RuntimeCollectibleBody body,
            Vector3 fixturePosition,
            PhysicalCaptureTiming timing)
        {
            contactModifier.SetPhysicalApertureBodies(session.CollectibleBodies);
            ResetExactFixturePose(body, fixturePosition);
            session.SetApertureDiameterForValidation(1.00f);
            session.SetAperturePositionForValidation(new Vector2(fixturePosition.x - 1.00f, fixturePosition.z));
            for (var settleStep = 0; settleStep < 4; settleStep++) yield return new WaitForFixedUpdate();
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            contactModifier.ResetDiagnostics();

            const float startOffset = -1.00f;
            const float finalOffset = 0f;
            const float sweepPerStep = 0.10f;
            var physicalEntryTime = -1f;
            for (var step = 1; step <= 180 && !body.ScoreCommitted; step++)
            {
                var offset = Mathf.Min(finalOffset, startOffset + sweepPerStep * step);
                session.SetAperturePositionForValidation(new Vector2(fixturePosition.x + offset, fixturePosition.z));
                body.Body.WakeUp();
                if (physicalEntryTime < 0f && Mathf.Abs(offset) <= 0.75f + 0.0001f)
                    physicalEntryTime = Time.fixedTime;
                yield return new WaitForFixedUpdate();
                if (physicalEntryTime < 0f) continue;
                if (timing.FallingSeconds < 0f && (body.State == CaptureLifecycleState.Falling || body.ScoreCommitted))
                    timing.FallingSeconds = Time.fixedTime - physicalEntryTime;
                if (timing.CommitSeconds < 0f && body.ScoreCommitted)
                    timing.CommitSeconds = Time.fixedTime - physicalEntryTime;
            }
            timing.IgnoredContacts = contactModifier.IgnoredContactCount;
        }

        private static IEnumerator SweepApertureUnderScoreBodyPreservingDiameter(
            PolarityArenaSession session,
            ApertureContactModifier contactModifier,
            RuntimeCollectibleBody body,
            Vector3 fixturePosition,
            PhysicalCaptureTiming timing)
        {
            contactModifier.SetPhysicalApertureBodies(session.CollectibleBodies);
            ResetExactFixturePose(body, fixturePosition);
            var startOffset = -(session.CaptureDiameter * 0.5f + body.RequiredCaptureDiameter * 0.5f + 0.50f);
            session.SetAperturePositionForValidation(new Vector2(fixturePosition.x + startOffset, fixturePosition.z));
            for (var settleStep = 0; settleStep < 4; settleStep++) yield return new WaitForFixedUpdate();
            Assert.That(body.State, Is.EqualTo(CaptureLifecycleState.Grounded));
            contactModifier.ResetDiagnostics();

            var physicalEntryTime = -1f;
            var sweepSteps = Mathf.CeilToInt(-startOffset / 0.10f);
            for (var step = 1; step <= sweepSteps + 180 && !body.ScoreCommitted; step++)
            {
                var offset = Mathf.Min(0f, startOffset + 0.10f * step);
                session.SetAperturePositionForValidation(new Vector2(fixturePosition.x + offset, fixturePosition.z));
                body.Body.WakeUp();
                if (physicalEntryTime < 0f && Mathf.Abs(offset) <=
                    session.CaptureDiameter * 0.5f + body.RequiredCaptureDiameter * 0.5f + 0.0001f)
                    physicalEntryTime = Time.fixedTime;
                yield return new WaitForFixedUpdate();
                if (physicalEntryTime < 0f) continue;
                if (timing.FallingSeconds < 0f && (body.State == CaptureLifecycleState.Falling || body.ScoreCommitted))
                    timing.FallingSeconds = Time.fixedTime - physicalEntryTime;
                if (timing.CommitSeconds < 0f && body.ScoreCommitted)
                    timing.CommitSeconds = Time.fixedTime - physicalEntryTime;
            }
            timing.IgnoredContacts = contactModifier.IgnoredContactCount;
        }

        private static float SampleDiameterDivergence01(
            PolarityArenaSession session,
            ApertureContactModifier contactModifier)
        {
            var diameters = new[]
            {
                session.SavedVisualDiameterForValidation,
                contactModifier.ContactCircleRadius * GrowthCurve.BaseDiameter /
                ApertureVisualContract.OuterRadius,
                session.CaptureDiameter,
                session.CommitEligibilityDiameterForValidation
            };
            var maximum = diameters.Max();
            var minimum = diameters.Min();
            return maximum <= 0f ? 0f : (maximum - minimum) / maximum;
        }

        private static void ResetExactFixturePose(RuntimeCollectibleBody body, Vector3 position)
        {
            if (!body.gameObject.activeSelf) body.gameObject.SetActive(true);
            body.transform.localScale = Vector3.one;
            body.transform.SetPositionAndRotation(position, Quaternion.identity);
            body.Body.position = position;
            body.Body.rotation = Quaternion.identity;
            body.Body.mass = 1f;
            body.Body.useGravity = true;
            body.Body.isKinematic = false;
            body.Body.constraints = RigidbodyConstraints.None;
            body.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.Body.interpolation = RigidbodyInterpolation.None;
            body.Body.linearVelocity = Vector3.zero;
            body.Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            body.Body.ResetCenterOfMass();
            body.Body.ResetInertiaTensor();
            body.Body.WakeUp();
        }

        private static void ConfigureFreeCollisionBody(RuntimeCollectibleBody body, float mass)
        {
            body.Collectible.definition.mass = mass;
            body.Body.mass = mass;
            body.Body.useGravity = false;
            body.Body.linearDamping = 0f;
            body.Body.angularDamping = 0f;
            body.Body.maxDepenetrationVelocity = 10f;
            body.Body.linearVelocity = Vector3.zero;
            body.Body.angularVelocity = Vector3.zero;
            body.Body.WakeUp();
            Physics.SyncTransforms();
            body.Body.ResetCenterOfMass();
            body.Body.ResetInertiaTensor();
        }

        private static CollectibleDefinitionAsset ConfigureAc14BoxFixture(
            RuntimeCollectibleBody body,
            Vector3 position,
            float footprint,
            float height,
            string fixtureName)
        {
            foreach (var existingCollider in body.GetComponentsInChildren<Collider>(true))
                UnityEngine.Object.DestroyImmediate(existingCollider);

            var colliderRoot = new GameObject($"PB_TEST_AC14_{fixtureName}_BoxCollider");
            colliderRoot.layer = body.gameObject.layer;
            colliderRoot.transform.SetParent(body.transform, false);
            colliderRoot.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
            var boxCollider = colliderRoot.AddComponent<BoxCollider>();
            boxCollider.size = new Vector3(footprint, height, footprint);

            var definition = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            definition.name = $"PB_TEST_AC14_{fixtureName}_Definition";
            definition.stableId = $"test-ac14-{fixtureName}";
            definition.normalizedDimensions = new Vector3(footprint, height, footprint);
            definition.mass = 1f;
            definition.value = 1;
            definition.semanticRole = $"AC14 deterministic {fixtureName} physical body";
            body.Collectible.definition = definition;
            body.Configure(body.StableInstanceId, CapturePolicy.PhysicalAperture, body.Body, body.Collectible);
            ResetExactFixturePose(body, position);
            body.ValidateOrThrow();
            return definition;
        }

        private static void CreateStressBodies(
            Transform parent,
            IReadOnlyList<RuntimeCollectibleBody> templates,
            ICollection<RuntimeCollectibleBody> clones,
            int count,
            int startIndex)
        {
            for (var localIndex = 0; localIndex < count; localIndex++)
            {
                var index = startIndex + localIndex;
                var column = index % 10;
                var row = (index / 10) % 8;
                var layer = index / 80;
                var position = new Vector3(-8.1f + column * 1.8f, 1.1f + layer * 0.8f, -6.3f + row * 1.8f);
                var template = templates[index % templates.Count];
                var cloneObject = UnityEngine.Object.Instantiate(template.gameObject, position,
                    Quaternion.Euler(0f, (index * 37) % 360, 0f), parent);
                cloneObject.name = $"PB_TEST_StressBody_{index + 1:000}_{template.Collectible.definition.stableId}";
                var clone = cloneObject.GetComponent<RuntimeCollectibleBody>();
                clone.Body.linearVelocity = Vector3.zero;
                clone.Body.angularVelocity = Vector3.zero;
                clone.Body.WakeUp();
                clones.Add(clone);
            }
            Physics.SyncTransforms();
        }

        private static void AssertStressBodiesFinite(IEnumerable<RuntimeCollectibleBody> clones, int semanticBodyCount)
        {
            foreach (var clone in clones)
            {
                Assert.That(clone, Is.Not.Null);
                Assert.That(clone.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(1));
                AssertFinite(clone.Body.position, semanticBodyCount + "-body position");
                AssertFinite(clone.Body.linearVelocity, semanticBodyCount + "-body velocity");
                AssertFinite(clone.Body.angularVelocity, semanticBodyCount + "-body angular velocity");
            }
        }

        private static float MeasureHorizontalRendererDiameter(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy &&
                                   IsApertureBodyRenderer(root.transform, renderer))
                .ToArray();
            Assert.That(renderers, Is.Not.Empty);
            var bounds = renderers[0].bounds;
            for (var index = 1; index < renderers.Length; index++) bounds.Encapsulate(renderers[index].bounds);
            return Mathf.Max(bounds.size.x, bounds.size.z);
        }

        private static bool IsApertureBodyRenderer(Transform aperture, Renderer renderer)
        {
            // Direction feedback is intentionally fixed-size and offset beyond the rim, so growth projection and
            // ghost-body diameter acceptance must measure the scaling Visual subtree, not ControlFeedbackRoot.
            var feedback = aperture == null ? null : aperture.Find("ControlFeedbackRoot");
            return feedback == null || renderer.transform != feedback && !renderer.transform.IsChildOf(feedback);
        }

        private static bool SnapshotsMatchExactly(GameplaySnapshot left, GameplaySnapshot right)
        {
            return left.scoreHalfUnits == right.scoreHalfUnits &&
                   Mathf.Approximately(left.rawScore, right.rawScore) &&
                   left.displayScore == right.displayScore &&
                   left.level == right.level &&
                   Mathf.Approximately(left.levelProgress01, right.levelProgress01) &&
                   Mathf.Approximately(left.visualDiameter, right.visualDiameter) &&
                   Mathf.Approximately(left.captureDiameter, right.captureDiameter);
        }

        private static int SceneObjectCount(Scene scene)
        {
            return scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Transform>(true).Length);
        }

        private static int SceneComponentCount(Scene scene)
        {
            return scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Component>(true).Length);
        }

        private static void AssertFinite(Vector3 value, string label)
        {
            Assert.That(IsFinite(value), Is.True, label + " contains NaN/Infinity: " + value);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private static float ViewportMargin(Vector3 viewport)
        {
            return Mathf.Min(viewport.x, 1f - viewport.x, viewport.y, 1f - viewport.y);
        }

        private static float MeasureProjectedRendererWidth(Camera camera, IEnumerable<Renderer> renderers, int pixelWidth)
        {
            var minimumX = float.PositiveInfinity;
            var maximumX = float.NegativeInfinity;
            foreach (var renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                var meshFilter = renderer.GetComponent<MeshFilter>();
                if (meshFilter != null && meshFilter.sharedMesh != null && meshFilter.sharedMesh.isReadable)
                {
                    foreach (var vertex in meshFilter.sharedMesh.vertices)
                    {
                        var viewport = camera.WorldToViewportPoint(meshFilter.transform.TransformPoint(vertex));
                        minimumX = Mathf.Min(minimumX, viewport.x);
                        maximumX = Mathf.Max(maximumX, viewport.x);
                    }
                    continue;
                }

                var bounds = renderer.bounds;
                for (var corner = 0; corner < 8; corner++)
                {
                    var viewport = camera.WorldToViewportPoint(new Vector3(
                        (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (corner & 4) == 0 ? bounds.min.z : bounds.max.z));
                    minimumX = Mathf.Min(minimumX, viewport.x);
                    maximumX = Mathf.Max(maximumX, viewport.x);
                }
            }
            Assert.That(minimumX, Is.LessThan(maximumX));
            return (maximumX - minimumX) * pixelWidth;
        }

        private static int CaptureApertureMaskWidth(
            Camera camera,
            Transform aperture,
            int width,
            int height,
            string outputPath)
        {
            const int maskLayer = 31;
            var feedback = aperture.Find("ControlFeedbackRoot");
            var hierarchy = aperture.GetComponentsInChildren<Transform>(true)
                .Where(transform => feedback == null || transform != feedback && !transform.IsChildOf(feedback))
                .ToArray();
            var originalLayers = hierarchy.ToDictionary(transform => transform, transform => transform.gameObject.layer);
            var renderers = aperture.GetComponentsInChildren<Renderer>(true)
                .Where(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy &&
                                   IsApertureBodyRenderer(aperture, renderer))
                .ToArray();
            var originalMaterials = renderers.ToDictionary(renderer => renderer, renderer => renderer.sharedMaterials);
            var originalTarget = camera.targetTexture;
            var originalMask = camera.cullingMask;
            var originalClearFlags = camera.clearFlags;
            var originalBackground = camera.backgroundColor;
            var originalAspect = camera.aspect;
            var originalActive = RenderTexture.active;
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            Assert.That(shader, Is.Not.Null, "No unlit shader is available for the AC12 pixel mask.");
            var maskMaterial = new Material(shader) { name = "PB_TEST_AC12_WhiteMask" };
            if (maskMaterial.HasProperty("_BaseColor")) maskMaterial.SetColor("_BaseColor", Color.white);
            if (maskMaterial.HasProperty("_Color")) maskMaterial.SetColor("_Color", Color.white);
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "PB_TEST_AC12_360x640",
                antiAliasing = 1,
                filterMode = FilterMode.Point
            };
            var readback = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                foreach (var transform in hierarchy) transform.gameObject.layer = maskLayer;
                foreach (var renderer in renderers)
                    renderer.sharedMaterials = renderer.sharedMaterials.Select(_ => maskMaterial).ToArray();
                camera.targetTexture = renderTexture;
                camera.cullingMask = 1 << maskLayer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.aspect = width / (float)height;
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                readback.Apply(false, false);
                File.WriteAllBytes(outputPath, readback.EncodeToPNG());

                var pixels = readback.GetPixels32();
                var minimumX = width;
                var maximumX = -1;
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var pixel = pixels[y * width + x];
                        if (pixel.r <= 16 && pixel.g <= 16 && pixel.b <= 16) continue;
                        minimumX = Mathf.Min(minimumX, x);
                        maximumX = Mathf.Max(maximumX, x);
                    }
                }
                Assert.That(maximumX, Is.GreaterThanOrEqualTo(minimumX), "AC12 aperture mask contained no visible pixels.");
                return maximumX - minimumX + 1;
            }
            finally
            {
                camera.targetTexture = originalTarget;
                camera.cullingMask = originalMask;
                camera.clearFlags = originalClearFlags;
                camera.backgroundColor = originalBackground;
                camera.aspect = originalAspect;
                RenderTexture.active = originalActive;
                foreach (var pair in originalLayers) pair.Key.gameObject.layer = pair.Value;
                foreach (var pair in originalMaterials) pair.Key.sharedMaterials = pair.Value;
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(renderTexture);
                UnityEngine.Object.DestroyImmediate(maskMaterial);
            }
        }
    }
}
