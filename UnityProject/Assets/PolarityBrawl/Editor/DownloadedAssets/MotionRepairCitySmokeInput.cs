using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Test-only partial for Editor assembly. No saved-scene or production edits.
    public static partial class MotionRepairRuntimeChecks
    {
        private const string CitySmokeScene = "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";
        private const string CitySmokeRevision = "c8005246bdc53f145f4ffbc0b4f1887a0fc1e6e0";
        private static bool EmptyTraffic => Environment.GetEnvironmentVariable("PB_MOTION_EMPTY_TRAFFIC") == "1";
        private static bool CitySmoke => Environment.GetEnvironmentVariable("PB_MOTION_CITY_SMOKE") == "1";
        private static string RequestedMotionScene => Environment.GetEnvironmentVariable("PB_MOTION_SCENE") ?? DownloadedAssetsProductionArenaBaker.ScenePath;
        private static bool cityStartRequested, cityStartReached, cityMoveReleased;
        private static double cityStartWall;
        private struct CityBodyState { public int Generation, State; public bool Active; }
        private static readonly Dictionary<int, CityBodyState> cityBodyStates = new Dictionary<int, CityBodyState>();

        private static string CityDigest(string assetPath)
        {
            var path = Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
            using var hash = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }

        private static bool EnsureCityFrontendStart()
        {
            if (!CitySmoke) return true;
            if (mode != "production" || (!EmptyTraffic && RequestedMotionScene != CitySmokeScene) ||
                SceneManager.GetActiveScene().path != RequestedMotionScene)
                throw new InvalidOperationException("City smoke requires production mode, explicit current CityDowntown scene.");
            var flow = FrontendFlowController.Active;
            if (!cityStartRequested)
            {
                var paths = new[] { RequestedMotionScene, "Assets/PolarityBrawl/Runtime/LivingTraffic/LivingTrafficAgent.cs", "Assets/PolarityBrawl/Runtime/LivingTraffic/LivingTrafficCoordinator.cs", "Assets/PolarityBrawl/Runtime/LivingTraffic/LivingTrafficMotionRig.cs", "Assets/PolarityBrawl/Runtime/Gameplay/PolarityArenaSession.cs", "Assets/PolarityBrawl/Runtime/LivingTraffic/LivingTrafficHumanClipPlayer.cs" };
                File.WriteAllText(Path.Combine(output, "city-source-binding.txt"), string.Join("\n", paths.Select(path => path + "=" + CityDigest(path))));
                if (flow == null || flow.Route != FrontendRoute.Home || flow.SelectedMode != FrontendMatchMode.Solo)
                    throw new InvalidOperationException("INPUT_NOT_REACHED: City frontend must be actual Home/Solo; observer does not force route/mode.");
                IReadOnlyList<LivingTrafficAgent> living = session.LivingTrafficCoordinator == null ? Array.Empty<LivingTrafficAgent>() : session.LivingTrafficCoordinator.Agents;
                var expectedBodies = EmptyTraffic ? (RequestedMotionScene.Contains("Harbor") ? 293 : RequestedMotionScene.Contains("Gardens") ? 298 : 413) : 1579;
                if (session.CollectibleBodies.Count != expectedBodies || living.Count != (EmptyTraffic ? 0 : 105) ||
                    living.Count(a => a.Role == LivingTrafficRole.Person) != (EmptyTraffic ? 0 : 30) ||
                    living.Count(a => a.Role == LivingTrafficRole.Vehicle) != (EmptyTraffic ? 0 : 75) ||
                    session.CollectibleBodies.Select(b => b.StableInstanceId).Distinct().Count() != expectedBodies)
                    throw new InvalidOperationException("City scene roster differs from the expected saved scene (1579 bodies/105 agents/30 people/75 vehicles with traffic) or contains duplicate body IDs.");
                File.WriteAllText(Path.Combine(output, "city-world-state.csv"),
                    "event,time,fixedTime,realtime,frame,id,bodyInstance,generation,state,active,x,y,z,qx,qy,qz,qw,scaleX,scaleY,scaleZ,mass\n");
                RecordCityWorldSnapshot("BEFORE_START", 0f, false);
                LogCityFrontend("BEFORE_START", flow);
                cityStartRequested = true; // Set before the one real request, never retry silently.
                cityStartWall = EditorApplication.timeSinceStartup;
                flow.BeginStartRequest();
                LogCityFrontend("AFTER_REQUEST", flow);
            }
            var reached = flow != null && flow.Route == FrontendRoute.Match &&
                flow.CapturedStartMode == FrontendMatchMode.Solo && session.enabled &&
                session.PresentationState == ArenaPresentationState.Playing;
            if (reached)
            {
                if (!cityStartReached)
                {
                    cityStartReached = true;
                    LogCityFrontend("MATCH_STATE_OBSERVED_NOT_UI_PASS", flow);
                    RecordCityWorldSnapshot("AFTER_START", 0f, false);
                }
                return true;
            }
            if (flow == null || flow.Route == FrontendRoute.PreparationFailed ||
                EditorApplication.timeSinceStartup - cityStartWall > 10.0)
            {
                LogCityFrontend("INPUT_NOT_REACHED", flow);
                throw new InvalidOperationException("INPUT_NOT_REACHED: one City BeginStartRequest did not reach enabled/Playing/Match/Solo.");
            }
            return false;
        }

        private static void LogCityFrontend(string tag, FrontendFlowController flow)
        {
            File.AppendAllText(Path.Combine(output, "city-frontend-input.txt"), tag +
                " wall=" + EditorApplication.timeSinceStartup.ToString(Inv) + " frame=" + Time.frameCount +
                " route=" + (flow != null ? flow.Route.ToString() : "missing") +
                " run=" + (flow != null ? flow.CurrentRunId : -1) + " enabled=" + session.enabled +
                " presentation=" + session.PresentationState + " gameplay=" + session.GameplaySimulationActive +
                " scale=" + F(Time.timeScale) + " input=public-method;not-UI-click;verdict=NONE\n");
        }

        private static void RecordCityWorldSnapshot(string tag, float time, bool changesOnly)
        {
            if (!CitySmoke)
            {
                if (changesOnly) return;
                var path = Path.Combine(output, "human-lifecycle-pose.csv");
                if (!File.Exists(path)) File.WriteAllText(path, "tag,time,wall,id,generation,state,phase,weight,bone,x,y,z,qx,qy,qz,qw\n");
                var poses = new StringBuilder();
                foreach (var actor in actors)
                {
                    if (actor.Role != LivingTrafficRole.Person) continue;
                    foreach (var bone in actor.MotionRig.VisualsRoot.GetComponentsInChildren<Transform>(true))
                    {
                        var q = bone.localRotation;
                        poses.Append(tag).Append(',').Append(F(time)).Append(',').Append(F(Time.realtimeSinceStartup))
                            .Append(',').Append(actor.StableInstanceId).Append(',').Append(actor.CollectibleBody.Generation)
                            .Append(',').Append(actor.CollectibleBody.State).Append(',').Append(F((float)actor.MotionRig.LibraryGaitPhase))
                            .Append(',').Append(F(actor.MotionRig.LibraryGaitWeight)).Append(',').Append(bone.name).Append(',')
                            .Append(V(bone.localPosition)).Append(',').Append(F(q.x)).Append(',').Append(F(q.y)).Append(',')
                            .Append(F(q.z)).Append(',').Append(F(q.w)).AppendLine();
                    }
                }
                File.AppendAllText(path, poses.ToString());
                return;
            }
            StringBuilder rows = null;
            foreach (var body in session.CollectibleBodies)
            {
                if (body == null) throw new InvalidOperationException("City observed roster lost a registered body.");
                var state = new CityBodyState { Generation = body.Generation, State = (int)body.State, Active = body.gameObject.activeInHierarchy };
                var key = body.GetInstanceID();
                if (changesOnly && cityBodyStates.TryGetValue(key, out var previous) &&
                    previous.Generation == state.Generation && previous.State == state.State && previous.Active == state.Active) continue;
                cityBodyStates[key] = state;
                if (rows == null) rows = new StringBuilder();
                var rb = body.Body; var p = rb.position; var q = rb.rotation;
                rows.Append(tag).Append(',').Append(F(time)).Append(',').Append(F(Time.fixedTime)).Append(',')
                    .Append(F(Time.realtimeSinceStartup)).Append(',').Append(Time.frameCount).Append(',')
                    .Append(body.StableInstanceId).Append(',').Append(rb.GetInstanceID()).Append(',').Append(state.Generation)
                    .Append(',').Append(body.State).Append(',').Append(state.Active ? 1 : 0).Append(',').Append(V(p)).Append(',')
                    .Append(F(q.x)).Append(',').Append(F(q.y)).Append(',').Append(F(q.z)).Append(',').Append(F(q.w)).Append(',')
                    .Append(V(body.transform.lossyScale)).Append(',').Append(F(rb.mass)).AppendLine();
            }
            if (rows != null) File.AppendAllText(Path.Combine(output, "city-world-state.csv"), rows.ToString());
        }
        private static bool CityProgress => CitySmoke && Environment.GetEnvironmentVariable("PB_MOTION_CITY_PROGRESS") == "1";
        private static RuntimeCollectibleBody progressTarget;
        private static float progressTargetAt, progressNextLog, progressCompletedAt = -1f;
        private static bool progressPerson, progressVehicle;
        private static readonly Dictionary<string, float> progressMovingAt = new Dictionary<string, float>();
        private static readonly Dictionary<string, float> progressRetryAfter = new Dictionary<string, float>();

        private struct CityRimMotion { public int Generation; public float Time, Speed; }
        private static readonly Dictionary<string, CityRimMotion> progressRimMotion = new Dictionary<string, CityRimMotion>();
        private static void ObserveProgressRim(RuntimeCollectibleBody body, CaptureLifecycleState next, Vector3 velocity)
        {
            if (!CityProgress || next != CaptureLifecycleState.RimContact || body.GetComponent<LivingTrafficAgent>() == null) return;
            progressRimMotion[body.StableInstanceId] = new CityRimMotion
            {
                Generation = body.Generation, Time = Time.time-startedAt,
                Speed = new Vector2(velocity.x, velocity.z).magnitude
            };
        }

        private static void ObserveProgressScore(RuntimeCollectibleBody body, int value)
        {
            if (!CityProgress) return;
            var elapsed = Time.time - startedAt;
            var agent = body.GetComponent<LivingTrafficAgent>();
            var movedRecently = progressMovingAt.TryGetValue(body.StableInstanceId, out var movedAt) && elapsed - movedAt < 3f;
            var movingAtRim = progressRimMotion.TryGetValue(body.StableInstanceId, out var rim) &&
                rim.Generation == body.Generation && rim.Speed > .3f;
            events.WriteLine("CITY_REAL_SCORE time=" + F(elapsed) + " id=" + body.StableInstanceId +
                " generation=" + body.Generation + " role=" + (agent == null ? "Prop" : agent.Role.ToString()) +
                " movingWithin3s=" + movedRecently + " lastMoving=" + F(movedAt) +
                " movingAtRim=" + movingAtRim + " rimTime=" + F(rim.Time) + " rimSpeed=" + F(rim.Speed) + " value=" + value +
                " total=" + session.ScoreHalfUnits + " diameter=" + F(session.CaptureDiameter) +
                " state=" + body.State + " boundsMinY=" + F(body.WorldBounds.min.y) +
                " boundsMaxY=" + F(body.WorldBounds.max.y));
            if (agent != null && movingAtRim)
            {
                if (agent.Role == LivingTrafficRole.Person) progressPerson = true;
                if (agent.Role == LivingTrafficRole.Vehicle) progressVehicle = true;
            }
            if (body == progressTarget) progressTarget = null;
            if (progressPerson && progressVehicle && progressCompletedAt < 0f)
            {
                progressCompletedAt = elapsed;
                events.WriteLine("CITY_MOVING_TARGETS_CAPTURED time=" + F(elapsed) + " realProgression=true");
            }
        }

        private static void TickCityProgress(float elapsed)
        {
            foreach (var agent in actors)
                if (agent.IsMotorEligible && new Vector2(agent.Body.linearVelocity.x, agent.Body.linearVelocity.z).magnitude > 0.3f)
                    progressMovingAt[agent.StableInstanceId] = elapsed;
            if (progressCompletedAt >= 0f)
            {
                session.SetMoveIntentOverride(Vector2.zero);
                session.SetTurboRequestForValidation(false);
                return;
            }
            if (progressTarget != null && (!progressTarget.gameObject.activeInHierarchy ||
                progressTarget.IsRevealInProgress || elapsed - progressTargetAt > 14f))
            {
                progressRetryAfter[progressTarget.StableInstanceId] = elapsed + 20f;
                progressTarget = null;
            }
            if (progressTarget == null)
            {
                float best = float.PositiveInfinity;
                foreach (var body in session.CollectibleBodies)
                {
                    if (body == null || !body.gameObject.activeInHierarchy || body.IsRevealInProgress ||
                        !body.IsCaptureEligible(session.VisibleOpeningDiameter) ||
                        progressRetryAfter.TryGetValue(body.StableInstanceId, out var after) && elapsed < after) continue;
                    var position = body.Body.position;
                    if (!body.IsFullyInsideAperture(new Vector3(position.x, session.AperturePosition.y, position.z),
                        session.VisibleOpeningDiameter * 0.5f)) continue;
                    var distance = Vector2.Distance(new Vector2(position.x, position.z),
                        new Vector2(session.AperturePosition.x, session.AperturePosition.z));
                    var agent = body.GetComponent<LivingTrafficAgent>();
                    var wanted = agent != null && (agent.Role == LivingTrafficRole.Person ? !progressPerson : !progressVehicle);
                    if (wanted && agent.IsMotorEligible && new Vector2(agent.Body.linearVelocity.x, agent.Body.linearVelocity.z).magnitude > .3f)
                        distance *= .05f;
                    else if (agent != null) distance += 100f;
                    if (distance >= best) continue;
                    best = distance;
                    progressTarget = body;
                }
                progressTargetAt = elapsed;
                events.WriteLine("CITY_MOVE_TARGET time=" + F(elapsed) + " id=" +
                    (progressTarget == null ? "none" : progressTarget.StableInstanceId) +
                    " diameter=" + F(session.CaptureDiameter) + " score=" + session.ScoreHalfUnits + " setters=move,turbo-only");
            }
            var intent = Vector2.zero;
            var turbo = false;
            if (progressTarget != null)
            {
                var agent = progressTarget.GetComponent<LivingTrafficAgent>();
                var aim = progressTarget.Body.position;
                if (agent != null && agent.IsMotorEligible) aim += progressTarget.Body.linearVelocity * .12f;
                var delta = aim - session.AperturePosition;
                intent = new Vector2(delta.x, delta.z);
                var distance = intent.magnitude;
                if (agent != null)
                {
                    turbo = distance > 1f && distance < session.VisibleOpeningDiameter * .5f + 5f && !session.TurboExhausted;
                    var followVelocity = agent.IsMotorEligible ? progressTarget.Body.linearVelocity : Vector3.zero;
                    intent = Vector2.ClampMagnitude((intent * 4f + new Vector2(followVelocity.x, followVelocity.z)) /
                        Mathf.Max(.1f, session.CurrentSpeedMetresPerSecond), 1f);
                }
                else intent = distance > .06f ? Vector2.ClampMagnitude(intent * 2f, 1f) : Vector2.zero;
            }
            session.SetMoveIntentOverride(intent);
            session.SetTurboRequestForValidation(turbo);
            if (elapsed >= progressNextLog)
            {
                progressNextLog = elapsed + .1f;
                events.WriteLine("CITY_INPUT time=" + F(elapsed) + " target=" + (progressTarget == null ? "none" : progressTarget.StableInstanceId) +
                    " move=" + F(intent.x) + "," + F(intent.y) + " turbo=" + turbo + " boost=" + session.BoostActive +
                    " aperture=" + V(session.AperturePosition) + " diameter=" + F(session.CaptureDiameter) + " score=" + session.ScoreHalfUnits);
            }
        }
        private static bool emptyFixturePooled;
        private static float emptyNextObservation;
        private static int emptyMaximumRestored;
        private static void TickEmptyTraffic(float elapsed)
        {
            if (elapsed >= 5f && !emptyFixturePooled)
            {
                emptyFixturePooled = true;
                events.WriteLine("EMPTY_POPULATION_FIXTURE boundary-input=pool-saved-props-through-legal-lifecycle;not-ordinary-capture-or-score-proof");
                foreach (var body in session.CollectibleBodies)
                {
                    if (body.State == CaptureLifecycleState.Grounded) body.TransitionTo(CaptureLifecycleState.RimContact, Time.fixedTime);
                    if (body.State == CaptureLifecycleState.RimContact) body.TransitionTo(CaptureLifecycleState.Falling, Time.fixedTime);
                    if (body.State == CaptureLifecycleState.Falling) body.TransitionTo(CaptureLifecycleState.CaptureCommitted, Time.fixedTime);
                    if (body.State == CaptureLifecycleState.CaptureCommitted) body.Pool(Time.fixedTime);
                }
                // Move away through ordinary control so the original groups may
                // reclaim their real saved slots under the existing clearance rules.
                session.SetMoveIntentOverride(Vector2.right);
            }
            if (elapsed >= 9f) session.SetMoveIntentOverride(Vector2.zero);
            if (elapsed < emptyNextObservation) return;
            emptyNextObservation = elapsed + 1f;
            throw new InvalidOperationException("Population-removal verification is outside the current owner scope.");
            var restored = session.CollectibleBodies.Count(body => body.Generation > 0 && body.gameObject.activeInHierarchy);
            emptyMaximumRestored = Math.Max(emptyMaximumRestored, restored);
            events.WriteLine("EMPTY_POPULATION_OBSERVATION time=" + F(elapsed) + " agents=0 coordinator=" +
                (session.LivingTrafficCoordinator == null ? "absent" : "PRESENT") + " savedBodies=" + session.CollectibleBodies.Count +
                " active=" + session.CollectibleBodies.Count(body => body.gameObject.activeInHierarchy) +
                " restoredGeneration=" + restored + " revealing=" + session.CollectibleBodies.Count(body => body.IsRevealInProgress) +
                " presentation=" + session.PresentationState);
            if (elapsed >= 70f && emptyMaximumRestored == 0)
                throw new InvalidOperationException("Empty-population fixture did not observe actual replenishment.");
        }
    }
}
