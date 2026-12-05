#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.SourceCampaign;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class SourceCampaignFiveLevelBotTests
    {
        private const float Acceleration = 2f;
        private readonly Report report = new Report();
        private string output, profilePath;
        private bool background;
        private float oldScale, oldAudioVolume;
        private bool oldAudioPause;
        private string ownerProfile;
        private bool environmentSaved;
        private bool pendingBoundsDiagnostic;
        private string diagnosticLevel;

        [UnityTest, Timeout(1500000)]
        public IEnumerator AllFiveLevelsThroughRealMotorAndCapture()
        {
            output = Environment.GetEnvironmentVariable("PB_SOURCE_BOT_DIR");
            Assert.That(string.IsNullOrEmpty(output), Is.False, "An isolated report directory is required.");
            Directory.CreateDirectory(output);
            profilePath = Path.Combine(output, "isolated-profile.json");
            if (File.Exists(profilePath)) File.Delete(profilePath);
            background = Application.runInBackground; oldScale = Time.timeScale;
            oldAudioVolume = AudioListener.volume; oldAudioPause = AudioListener.pause;
            ownerProfile = PlayerPrefs.GetString(PlayerProfileService.StorageKey, "");
            environmentSaved = true;
            Application.logMessageReceived += ObserveRuntimeLog;
            Application.runInBackground = true;
            PlayerProfileService.ResetForTests(new FileStore(profilePath));
            PlayerProfileService.SetPlayerName("Batch Bot");
            PlayerProfileService.CompleteTutorial();
            report.createdUtc = DateTime.UtcNow.ToString("O");
            report.environment = "Unity " + Application.unityVersion + ";Editor PlayMode batchmode,no window;scaled simulation x2;unchanged fixed timestep;file-backed isolated profile;noPlayer";
            report.profile = profilePath;
            foreach (var id in SourceCampaignCatalog.LevelIds)
                foreach (var req in new[] { "COMPLETE", "PAUSE", "RESUME", "RESTART", "TRANSITION", "SAVE" })
                    Block(id, req, "Complete real scenario", "Scenario pending; an interrupted smoke run leaves this requirement blocked. See Unity log.");
            Write();
            try
            {
                LoadingScreenPresentation.Cancel();
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(CityMapSceneCatalog.OriginalScenePath,
                    new LoadSceneParameters(LoadSceneMode.Single));
                for (var i = 0; i < 8; i++) yield return null;
                FocusFixture();
                var entry = Object.FindFirstObjectByType<CityMapCatalogController>();
                Add("L001", "ENTRY", "Select L001 through production Arena route", "Accepted explicit campaign selection", entry != null && entry.StartSourceCampaignLevel("L001"), "entry route call;legacydefault unchanged");
                foreach (var id in SourceCampaignCatalog.LevelIds)
                {
                    yield return WaitForLevel(id);
                    var source = Object.FindFirstObjectByType<SourceCampaignSceneSession>();
                    if (source == null || source.LevelId != id || source.Stage == SourceCampaignStage.Idle)
                    {
                        foreach (var req in new[] { "COMPLETE", "PAUSE", "RESUME", "RESTART", "TRANSITION", "SAVE" })
                            Block(id, req, "Real playable run required", "Scene/run unavailable or locked after prior failure");
                        Write();
                        LoadingScreenPresentation.Cancel();
                        var nextId = SourceCampaignCatalog.Next(id);
                        if (nextId != null)
                        {
                            FocusFixture();
                            Object.FindFirstObjectByType<CityMapCatalogController>()?.StartSourceCampaignLevel(nextId);
                        }
                        continue;
                    }
                    yield return VerifyLevel(source);
                    Write();
                }
                Add("ALL", "OWNER_PROFILE", "Read owner PlayerPrefs after isolated run", "Owner profile bytes unchanged",
                    PlayerPrefs.GetString(PlayerProfileService.StorageKey, "") == ownerProfile, "profile store isolation;original PlayerPrefs key compared");
            }
            finally
            {
                foreach (var id in SourceCampaignCatalog.LevelIds)
                    foreach (var req in new[] { "COMPLETE", "PAUSE", "RESUME", "RESTART", "TRANSITION", "SAVE" })
                        if (!report.rows.Any(r => r.id == id + "-" + req))
                            Block(id, req, "Complete real scenario", "Run interrupted by smoke/runtime exception;see Unity log");
                Write();
                RestoreEnvironment();
            }
            // Completion/control/durable transitions must pass. These additional evidence
            // gaps remain explicitly BLOCKED in the report and cannot confer a visual/audio PASS.
            Assert.That(report.rows.All(r => r.status == "ПРОЙДЕНО" || r.id.EndsWith("AUDIO") ||
                r.id.EndsWith("CARGO_OBSERVATION") || r.id.EndsWith("LOADING_FADE")), Is.True,
                "See complete five-level requirements in " + Path.Combine(output, "results.json"));
        }

        [TearDown]
        public void PreserveReportAfterSmokeFailure()
        {
            if (!string.IsNullOrEmpty(output) && Directory.Exists(output)) Write();
            RestoreEnvironment();
        }

        private void RestoreEnvironment()
        {
            if (!environmentSaved) return;
            Application.logMessageReceived -= ObserveRuntimeLog;
            Object.FindFirstObjectByType<PolarityArenaSession>()?.ClearMoveIntentOverride();
            PlayerProfileService.ResetForTests(CreateBatchRegressionStore() ?? new PlayerPrefsLocalSettingsStore());
            Application.runInBackground = background; Time.timeScale = oldScale;
            AudioListener.volume = oldAudioVolume; AudioListener.pause = oldAudioPause;
            environmentSaved = false;
        }

        internal static ILocalSettingsStore CreateBatchRegressionStore()
        {
            var directory = Environment.GetEnvironmentVariable("PB_SOURCE_BOT_DIR");
            if (!Application.isBatchMode || string.IsNullOrEmpty(directory)) return null;
            Directory.CreateDirectory(directory);
            return new FileStore(Path.Combine(directory, "isolated-native-regressions-profile.json"));
        }

        private void ObserveRuntimeLog(string message, string stack, LogType type)
        {
            if (!message.Contains("Invalid worldAABB")) return;
            pendingBoundsDiagnostic = true;
            Add(diagnosticLevel ?? "ALL", "BOUNDS_SMOKE", "Observe Unity assertion during actual play", "No invalid world bounds",
                false, message);
            Write();
        }

        private IEnumerator VerifyLevel(SourceCampaignSceneSession source)
        {
            var id = source.LevelId;
            diagnosticLevel = id;
            var session = source.Session;
            FocusFixture();
            Time.timeScale = Acceleration;
            AudioListener.pause = false; AudioListener.volume = 1;
            var probe = session.GameplayCamera.gameObject.AddComponent<SourceCampaignAudioProbe>();
            var captureEvents = new List<CaptureRecord>();
            Action<RuntimeCollectibleBody, int> record = (body, value) => captureEvents.Add(new CaptureRecord
            {
                id = body.StableInstanceId, generation = body.Generation, valueHU = value,
                simulationTime = Time.time, y = body.VisibleWorldBounds.max.y, points = session.ScoreHalfUnits / 2,
                size = session.Snapshot.level, motor = session.AperturePosition,
                cargo = body.CargoCarrier != null, bundledCargo = body.CapturedWithCarrier
            });
            session.ScoreCommitted += record;
            Frame(source, "spawn");
            TechnicalFrame(source);
            var startTime = source.RemainingSeconds;
            var traffic = session.LivingTrafficCoordinator.Agents.Where(a => a != null).ToArray();
            var trafficPositions = traffic.Select(a => a.Body.position).ToArray();
            var startPosition = session.AperturePosition;
            session.SetMoveIntentOverride(Vector2.right);
            var until = Time.time + 1.2f;
            while (Time.time < until && session.GameplaySimulationActive) yield return null;
            session.SetMoveIntentOverride(Vector2.zero);
            var movement = Vector3.Distance(startPosition, session.AperturePosition);
            var movedTraffic = traffic.Where((a, i) => Vector3.Distance(a.Body.position, trafficPositions[i]) > .02f).Count();
            Add(id, "MOTOR_TRAFFIC", "Move with real input and advance fixed physics", "Motor moves;native traffic follows saved routes", movement > .2f && movedTraffic > 0,
                "motor metres=" + movement + ";moving traffic=" + movedTraffic + "/" + traffic.Length);
            var pausedTimer = source.RemainingSeconds;
            var pausedPosition = session.AperturePosition;
            var pausedScore = session.ScoreHalfUnits;
            trafficPositions = traffic.Select(a => a.Body.position).ToArray();
            session.Pause();
            for (var i = 0; i < 8; i++) yield return null;
            var pauseOk = session.PresentationState == ArenaPresentationState.Paused && Time.timeScale == 0 &&
                Mathf.Abs(source.RemainingSeconds - pausedTimer) < .001f && session.ScoreHalfUnits == pausedScore &&
                Vector3.Distance(session.AperturePosition, pausedPosition) < .001f &&
                traffic.Where((a, i) => Vector3.Distance(a.Body.position, trafficPositions[i]) > .001f).Count() == 0;
            Add(id, "PAUSE", "Call real session.Pause and wait8frames", "Timer,score,motor,traffic freeze", pauseOk, "paused timer=" + source.RemainingSeconds + ";scale=" + Time.timeScale);
            Frame(source, "pause");
            session.Resume(); Time.timeScale = Acceleration;
            until = Time.time + .5f;
            while (Time.time < until && session.GameplaySimulationActive) yield return null;
            Add(id, "RESUME", "Call real session.Resume", "Real gameplay resumes and countdown advances",
                session.GameplaySimulationActive && source.RemainingSeconds < pausedTimer, "remaining=" + source.RemainingSeconds);
            yield return Drive(source, true, captureEvents);
            var hadCapture = captureEvents.Count > 0;
            source.RestartRun(); Time.timeScale = Acceleration;
            session.SetMoveIntentOverride(Vector2.zero);
            var restartOk = hadCapture && session.ScoreHalfUnits == 0 && source.CapturedObjectiveCount == 0 && source.SizeIndex == 1 &&
                Mathf.Abs(source.RemainingSeconds - SourceCampaignCatalog.Duration(id)) < .001f &&
                source.Stage == SourceCampaignStage.Score && source.Objectives.All(b => !b.ScoreCommitted &&
                    Vector3.Distance(b.Body.position, b.SpawnPosition) < .01f);
            restartOk &= VerifyAutomotiveRestart(source, traffic);
            Add(id, "RESTART", "After real capture call production RestartRun", "Saved physical roster,score,size,timer,phase reset;no reward", restartOk,
                "capture before restart=" + hadCapture + ";score=" + session.ScoreHalfUnits + ";objectives=" + source.CapturedObjectiveCount);
            captureEvents.Clear(); Frame(source, "restart");
            yield return Drive(source, false, captureEvents);
            session.SetMoveIntentOverride(Vector2.zero);
            var complete = source.Stage == SourceCampaignStage.Success;
            File.WriteAllText(Path.Combine(output, id + "-remaining-targets.json"), JsonUtility.ToJson(new BodyPoses
            { rows = source.Objectives.Where(b => !source.IsObjectiveCaptured(b)).Select(Pose).ToArray() }, true));
            File.WriteAllText(Path.Combine(output, id + "-captures.json"), JsonUtility.ToJson(new CaptureLog { rows = captureEvents.ToArray() }, true));
            Add(id, "COMPLETE", "Bot motor visits physically eligible authored targets", id == "L001" ? "500points then actual tower commit produces success" : "Real objective completion produces success", complete,
                "stage=" + source.Stage + ";points=" + source.Points + ";captures=" + source.CapturedObjectiveCount + ";remaining=" + source.RemainingSeconds + ";" + id + "-captures.json");
            var independent = captureEvents.Count(r => r.cargo && !r.bundledCargo);
            var bundled = captureEvents.Count(r => r.cargo && r.bundledCargo);
            var motorProof = session.GetComponent<SourceCampaignBotMotor>();
            File.WriteAllText(Path.Combine(output, id + "-cargo-release-observations.json"), JsonUtility.ToJson(
                new CargoReleases { rows = motorProof.Releases.ToArray() }, true));
            if (independent > 0 && bundled > 0 && motorProof.Releases.Count > 0)
                Add(id, "CARGO_OBSERVATION", "Observe native collision release and actual capture commits during source gameplay",
                    "Physical release plus independent and bundled cargo captures", true,
                    "released dynamic=" + motorProof.Releases.Count + ";independent=" + independent + ";bundled=" + bundled + ";captures/release observations JSON");
            else Block(id, "CARGO_OBSERVATION", "Physical release and both cargo capture modes",
                "Automatic route observed release=" + motorProof.Releases.Count + ";independent=" + independent + ";bundled=" + bundled + ";missing observations cannot prove this source scenario");
            Frame(source, complete ? "success" : "incomplete");
            if (complete && id == "L001")
            {
                var confetti = source.gameObject.scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                    .Single(image => image.name == "SuccessConfetti");
                var path = Path.Combine(output, id + "-success-animation.csv");
                File.WriteAllText(path, "unscaledTime,sprite,stage,rewardsVisible\n");
                var confettiUntil = Time.realtimeSinceStartup + 4f;
                var frames = 0;
                Sprite previous = null;
                while (frames < 6 && Time.realtimeSinceStartup < confettiUntil)
                {
                    yield return null;
                    if (confetti.sprite == previous) continue;
                    previous = confetti.sprite;
                    Frame(source, "success-animation-" + frames.ToString("00"));
                    File.AppendAllText(path, Time.unscaledTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                        previous.name + "," + source.Stage + "," + source.RewardsVisible + "\n");
                    frames++;
                }
            }
            var wave = probe.Save(Path.Combine(output, id + "-playback.wav"));
            if (wave) Add(id, "AUDIO", "Record listener OnAudioFilterRead playback samples", "Nonzero actual audio samples", true, id + "-playback.wav samples=" + probe.SampleCount + ";peak=" + probe.Peak);
            else Block(id, "AUDIO", "Actual audio playback recording", "Headless listener supplied no nonzero samples;event routing does not prove playback");
            session.ScoreCommitted -= record;
            if (complete)
            {
                var rewardsOpened = source.ContinueToRewards();
                Add(id, "REWARDS_ROUTE", "Production ContinueToRewards after physical completion", "Separate rewards presentation opens before claim",
                    rewardsOpened && source.RewardsVisible && !source.RewardClaimed, "rewardsOpened=" + rewardsOpened);
                Frame(source, "rewards");
                var beforeCoins = PlayerProfileService.Profile.campaign.coins;
                var claimed = source.ClaimReward();
                var afterCoins = PlayerProfileService.Profile.campaign.coins;
                var duplicate = source.ClaimReward();
                PlayerProfileService.ResetForTests(new FileStore(profilePath));
                var reloaded = PlayerProfileService.Profile.campaign;
                var clear = reloaded.levelRecords.SingleOrDefault(r => r.levelId == id);
                Add(id, "SAVE", "Real clear/claim twice then reload file-backed profile service", "Durable clear,successor unlock,exactly200coins once",
                    source.CompletionSaved && claimed && duplicate && afterCoins == beforeCoins + 200 && reloaded.coins == afterCoins &&
                    clear != null && clear.cleared && reloaded.highestUnlockedLevel >= SourceCampaignCatalog.Ordinal(id) + 1,
                    "coins=" + beforeCoins + "→" + afterCoins + ";reload=" + reloaded.coins + ";highest=" + reloaded.highestUnlockedLevel + ";error=" + source.StorageError);
                var nextId = SourceCampaignCatalog.Next(id);
                var accepted = source.GoNext();
                if (nextId != null) yield return WaitForLevel(nextId);
                else for (var i = 0; i < 3; i++) yield return null;
                var loaded = nextId == null ? FrontendFlowController.Active.Route == FrontendRoute.Home :
                    Object.FindFirstObjectByType<SourceCampaignSceneSession>()?.LevelId == nextId;
                Add(id, "TRANSITION", "Production GoNext after claim", nextId == null ? "Return to preserved Home" : "Loading restores and starts " + nextId,
                    accepted && loaded, "accepted=" + accepted + ";activeScene=" + SceneManager.GetActiveScene().path);
            }
            else
            {
                Block(id, "SAVE", "Completion and reward survive profile reload", "Completion not reached");
                Block(id, "TRANSITION", "Unlocked real successor starts", "Completion not reached");
            }
        }

        private IEnumerator Drive(SourceCampaignSceneSession source, bool oneCapture, List<CaptureRecord> records)
        {
            var session = source.Session;
            var motor = session.GetComponent<SourceCampaignBotMotor>();
            if (motor == null) motor = session.gameObject.AddComponent<SourceCampaignBotMotor>();
            motor.Session = session; motor.Source = source;
            motor.BindCargo();
            var avoided = new HashSet<string>();
            RuntimeCollectibleBody target = null;
            var deadline = Time.time + (oneCapture ? 90f : SourceCampaignCatalog.Duration(source.LevelId) - 5f);
            var targetUntil = 0f;
            var previousStage = source.Stage;
            var lastFrame = Time.time;
            var frames = 0;
            var lastProgress = Time.time;
            var lastSize = source.SizeIndex;
            var retries = 0;
            var towerFrames = 0;
            var lastTowerFrame = -100f;
            var announcementFrames = 0;
            var lastAnnouncementFrame = -100f;
            var banner = source.gameObject.scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                .FirstOrDefault(image => image.name == "TowerAnnouncement");
            while (Time.time < deadline && (source.Stage == SourceCampaignStage.Score || source.Stage == SourceCampaignStage.Tower))
            {
                if (oneCapture && records.Count > 0) break;
                if (!session.GameplaySimulationActive) { FocusFixture(); yield return null; continue; }
                if (Time.timeScale != Acceleration) Time.timeScale = Acceleration;
                if (!oneCapture && banner != null && banner.gameObject.activeInHierarchy)
                {
                    // Wait using ordinary zero movement input while recording actual UI
                    // playback. The simulation, countdown and physical bodies keep running.
                    motor.Target = null;
                    session.SetMoveIntentOverride(Vector2.zero);
                    if (Time.time - lastAnnouncementFrame >= 1f / 12f)
                    {
                        Frame(source, "announcement-" + announcementFrames.ToString("00"));
                        var path = Path.Combine(output, source.LevelId + "-announcement.csv");
                        if (announcementFrames == 0) File.WriteAllText(path, "simulationTime,remainingSeconds,sprite,points,size\n");
                        File.AppendAllText(path, Time.time.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                            source.RemainingSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                            banner.sprite.name + "," + source.Points + "," + source.SizeIndex + "\n");
                        announcementFrames++; lastAnnouncementFrame = Time.time;
                    }
                    yield return null;
                    continue;
                }
                if (lastSize != source.SizeIndex) { avoided.Clear(); lastSize = source.SizeIndex; }
                if (pendingBoundsDiagnostic)
                {
                    pendingBoundsDiagnostic = false;
                    var poses = session.CollectibleBodies.Select(Pose).ToArray();
                    File.WriteAllText(Path.Combine(output, source.LevelId + "-bounds-diagnostic.json"), JsonUtility.ToJson(new BodyPoses { rows = poses }, true));
                }
                if (target == null || source.IsObjectiveCaptured(target) || Time.time >= targetUntil)
                {
                    if (target != null && !source.IsObjectiveCaptured(target)) avoided.Add(target.StableInstanceId);
                    var eligible = source.Objectives.Where(b => !source.IsObjectiveCaptured(b) && !avoided.Contains(b.StableInstanceId) &&
                            (b != source.ObjectiveTower || source.LevelId != "L001" || source.Stage == SourceCampaignStage.Tower) &&
                            b.VisibleWorldBounds.max.y >= session.WorkshopSupportY - session.VisibleOpeningDiameter &&
                            b.IsCaptureEligible(session.VisibleOpeningDiameter * .98f) && motor.ApproachIsSafe(b)).ToArray();
                    // A body already far below the floor cannot be reached by ordinary
                    // surface movement. Keep it in the objective count/failure report,
                    // but spend the remaining run time on physically reachable targets.
                    // Clear actual nearby obstacles before bringing the opening under the tall body.
                    // This is ordinary movement/capture, not removal or a physical-state override.
                    var tower = source.ObjectiveTower;
                    var neighbors = source.Stage == SourceCampaignStage.Tower && tower != null
                        ? eligible.Where(b => b != tower && b.gameObject.activeInHierarchy &&
                            b.VisibleWorldBounds.max.y >= session.WorkshopSupportY &&
                            HorizontalBoundsDistance(b.VisibleWorldBounds, tower.Body.position) < tower.RequiredCaptureDiameter * .5f + 2f)
                        : Enumerable.Empty<RuntimeCollectibleBody>();
                    // For the finite 100% goal, collect road props and small eligible props before large
                    // structures can physically knock them away. This only changes real
                    // movement choices; the map, bodies, score and capture rules stay intact.
                    var percentageGoal = source.LevelId == "L004" || source.LevelId == "L005";
                    target = neighbors.OrderBy(b => (b.Body.position - session.AperturePosition).sqrMagnitude).FirstOrDefault() ??
                        eligible.OrderBy(b => source.Stage == SourceCampaignStage.Tower && b == tower ? -1f :
                            percentageGoal ? (motor.IsPriorityStand(b) ? -1f : b.StableInstanceId.StartsWith("dx-route-", StringComparison.Ordinal)
                                ? -.5f : b.RequiredCaptureDiameter) :
                            (b.Body.position - session.AperturePosition).sqrMagnitude)
                        .ThenBy(b => (b.Body.position - session.AperturePosition).sqrMagnitude).FirstOrDefault();
                    if (target == null)
                    {
                        if (avoided.Count > 0 && retries++ < 2) { avoided.Clear(); continue; }
                        break;
                    }
                    var distance = Vector2.Distance(new Vector2(target.Body.position.x, target.Body.position.z),
                        new Vector2(session.AperturePosition.x, session.AperturePosition.z));
                    targetUntil = Time.time + Mathf.Clamp(distance / Mathf.Max(.1f, session.CurrentSpeedMetresPerSecond * .8f) + 24f, 24f, 120f);
                }
                motor.Target = target;
                if (!oneCapture && target == source.ObjectiveTower && source.Stage == SourceCampaignStage.Tower &&
                    (target.State != CaptureLifecycleState.Grounded || Vector3.Distance(target.Body.position, session.AperturePosition) < 20f) &&
                    towerFrames < 16 && Time.time - lastTowerFrame >= .75f)
                {
                    Frame(source, "tower-" + towerFrames.ToString("00"));
                    towerFrames++; lastTowerFrame = Time.time;
                }
                if (Time.time - lastProgress >= 60f)
                {
                    Debug.Log("PB_SOURCE_BOT_PROGRESS " + source.LevelId + " phase=" + source.Stage + " points=" + source.Points +
                        " captured=" + source.CapturedObjectiveCount + "/" + source.Objectives.Count + " remaining=" + source.RemainingSeconds);
                    lastProgress = Time.time;
                    File.WriteAllText(Path.Combine(output, source.LevelId + "-checkpoint-poses.json"),
                        JsonUtility.ToJson(new BodyPoses { rows = session.CollectibleBodies.Select(Pose).ToArray() }, true));
                    File.WriteAllText(Path.Combine(output, source.LevelId + "-checkpoint-navigation.json"),
                        JsonUtility.ToJson(new SourceNavigationLog { rows = motor.Samples.ToArray() }, true));
                    File.WriteAllText(Path.Combine(output, source.LevelId + "-checkpoint-captures.json"),
                        JsonUtility.ToJson(new CaptureLog { rows = records.ToArray() }, true));
                }
                if (!oneCapture && (source.Stage != previousStage || frames < 12 && Time.time - lastFrame >= 4f))
                {
                    Frame(source, "motion-" + frames.ToString("00")); lastFrame = Time.time; frames++; previousStage = source.Stage;
                }
                yield return null;
            }
            motor.Target = null;
            session.SetMoveIntentOverride(Vector2.zero);
            File.WriteAllText(Path.Combine(output, source.LevelId + (oneCapture ? "-restart-navigation.json" : "-navigation.json")),
                JsonUtility.ToJson(new SourceNavigationLog { rows = motor.Samples.ToArray() }, true));
            if (target != null && !target.ScoreCommitted)
                File.WriteAllText(Path.Combine(output, source.LevelId + "-last-target.txt"), target.StableInstanceId + ";state=" + target.State + ";required=" + target.RequiredCaptureDiameter + ";size=" + session.CaptureDiameter + ";position=" + target.Body.position);
        }

        private static float HorizontalBoundsDistance(Bounds bounds, Vector3 point)
        {
            var dx = Mathf.Max(0f, Mathf.Abs(bounds.center.x - point.x) - bounds.extents.x);
            var dz = Mathf.Max(0f, Mathf.Abs(bounds.center.z - point.z) - bounds.extents.z);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private bool VerifyAutomotiveRestart(SourceCampaignSceneSession source,
            PolarityBrawl.Runtime.LivingTraffic.LivingTrafficAgent[] agents)
        {
            var session = source.Session;
            var trucks = session.gameObject.scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<PolarityBrawl.Runtime.LivingTraffic.CargoTruck>(true)).ToArray();
            var reserves = new HashSet<RuntimeCollectibleBody>(trucks.SelectMany(t => t.Cargo.Skip(t.LoadCapacity)));
            var inactive = session.CollectibleBodies.Where(b => !b.gameObject.activeSelf).ToArray();
            var lines = new List<string> { "kind,id,count,expected,actual,passed" };
            var restored = agents.Length == 105 && trucks.Length == 8 && reserves.Count == 512 && reserves.SetEquals(inactive);
            foreach (var actor in agents)
            {
                var error = Vector3.Distance(actor.Body.position, actor.CollectibleBody.SpawnPosition);
                var activePlan = session.LivingTrafficCoordinator.TryGetVehicleManeuver(actor.CoordinatorOrder,
                    out var phase, out _, out _, out _, out var attempts, out _, out _, out _, out _);
                var ok = error < .001f && actor.CollectibleBody.gameObject.activeInHierarchy &&
                    !actor.CollectibleBody.ScoreCommitted && actor.CollectibleBody.State == CaptureLifecycleState.Grounded &&
                    !activePlan && phase == 0 && attempts == 0;
                restored &= ok;
                lines.Add(FormattableString.Invariant($"actor,{actor.StableInstanceId},1,spawnAndEmptyPlan,{error:R}/{phase}/{attempts},{ok}"));
            }
            foreach (var truck in trucks)
            {
                var ok = truck.LoadedCargoCount == truck.LoadCapacity &&
                    truck.Cargo.Take(truck.LoadCapacity).All(b => b.gameObject.activeInHierarchy && b.IsTransportCarried && !b.ScoreCommitted) &&
                    truck.Cargo.Skip(truck.LoadCapacity).All(b => !b.gameObject.activeSelf && b.State == CaptureLifecycleState.Pooled && !b.ScoreCommitted);
                restored &= ok;
                lines.Add(FormattableString.Invariant($"truck,{truck.Carrier.StableInstanceId},{truck.Cargo.Count},{truck.LoadCapacity},{truck.LoadedCargoCount},{ok}"));
            }
            var expectedActive = session.CollectibleBodies.Count - reserves.Count;
            var actualActive = session.ActiveBodyCount;
            restored &= expectedActive == actualActive;
            lines.Add(FormattableString.Invariant($"roster,all,{session.CollectibleBodies.Count},{expectedActive},{actualActive},{expectedActive == actualActive}"));
            File.WriteAllLines(Path.Combine(output, source.LevelId + "-automotive-restart.csv"), lines);
            Add(source.LevelId, "AUTOMOTIVE_RESTART", "Observe native actors,trucks and reserve after actual RestartRun",
                "Saved actor poses and maneuver state reset;held load restored;only authored reserve inactive", restored,
                "actors=" + agents.Length + ";trucks=" + trucks.Length + ";reserve=" + reserves.Count +
                ";active=" + actualActive + "/" + session.CollectibleBodies.Count + ";automotive-restart.csv");
            return restored;
        }

        private static BodyPose Pose(RuntimeCollectibleBody b) => new BodyPose { id = b.StableInstanceId,
            active = b.gameObject.activeInHierarchy, position = b.Body.position, velocity = b.Body.linearVelocity,
            rotation = b.Body.rotation, scale = b.transform.lossyScale, state = b.State.ToString(),
            boundsCenter = b.WorldBounds.center, boundsSize = b.WorldBounds.size, requiredDiameter = b.RequiredCaptureDiameter };

        private IEnumerator WaitForLevel(string id)
        {
            var deadline = Time.realtimeSinceStartup + 120f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var source = Object.FindFirstObjectByType<SourceCampaignSceneSession>();
                var activeLoading = LoadingScreenPresentation.Active;
                if (source != null && source.LevelId == id && source.Stage != SourceCampaignStage.Idle &&
                    (activeLoading == null || activeLoading.Stage == "ready" && activeLoading.Progress == 1f)) break;
                yield return null;
            }
            FocusFixture();
            var loading = LoadingScreenPresentation.Active;
            if (loading != null)
            {
                Add(id, "LOADING_READY", "Observe production loading readiness after scene restore", "Ready signal and 100% progress",
                    loading.Stage == "ready" && loading.Progress == 1, "stage=" + loading.Stage + ";progress=" + loading.Progress);
                // Existing fixture: windowless batchmode never emits WaitForEndOfFrame used to retire the overlay.
                Block(id, "LOADING_FADE", "Observe unchanged production overlay retire itself",
                    "Windowless batchmode does not emit the WaitForEndOfFrame used by the protected loading screen; only ready/100% and scene restoration are verified. Fixture cancels after ready; full fade is unverified.");
                LoadingScreenPresentation.Cancel();
            }
        }

        private static void FocusFixture()
        {
            foreach (var platform in Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None))
                typeof(PlatformRuntimeController).GetMethod("OnApplicationFocus", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(platform, new object[] { true });
        }

        private void Frame(SourceCampaignSceneSession source, string state)
        {
            var session = source.Session;
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
                .Where(c => c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
            var modes = canvases.Select(c => c.renderMode).ToArray(); var cameras = canvases.Select(c => c.worldCamera).ToArray();
            var distances = canvases.Select(c => c.planeDistance).ToArray();
            try
            {
                foreach (var c in canvases) { c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = session.GameplayCamera; c.planeDistance = 1f; }
                Canvas.ForceUpdateCanvases();
                var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("PolarityBrawl.Editor.SourceCampaignEvidence")).First(t => t != null);
                type.GetMethod("Capture").Invoke(null, new object[] { session.GameplayCamera, 1280, 720, Path.Combine(output, source.LevelId + "-" + state + ".png") });
                File.WriteAllText(Path.Combine(output, source.LevelId + "-" + state + ".json"), JsonUtility.ToJson(new FrameState
                { level = source.LevelId, state = state, phase = source.Stage.ToString(), simulationTime = Time.time, points = source.Points,
                    size = source.SizeIndex, cameraPosition = session.GameplayCamera.transform.position, cameraRotation = session.GameplayCamera.transform.rotation,
                    motor = session.AperturePosition, orthographicSize = session.GameplayCamera.orthographicSize,
                    nativeSceneSha256 = SceneHash(session.gameObject.scene.path), sourceSceneSha256 = SceneHash(source.gameObject.scene.path),
                    tower = source.ObjectiveTower == null ? null : Pose(source.ObjectiveTower) }, true));
            }
            finally { for (var i = 0; i < canvases.Length; i++) { canvases[i].renderMode = modes[i]; canvases[i].worldCamera = cameras[i]; canvases[i].planeDistance = distances[i]; } }
        }

        private static string SceneHash(string path)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var absolute = Path.Combine(Path.GetDirectoryName(Application.dataPath), path);
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(absolute))).Replace("-", "").ToLowerInvariant();
        }

        private void TechnicalFrame(SourceCampaignSceneSession source)
        {
            var path = Path.Combine(Directory.GetParent(output).FullName, "before", "CityDowntown-spawn.json");
            if (!File.Exists(path)) throw new InvalidOperationException("Matched BEFORE camera receipt is required.");
            var before = JsonUtility.FromJson<TechnicalCamera>(File.ReadAllText(path));
            var camera = source.Session.GameplayCamera;
            var position = camera.transform.position; var rotation = camera.transform.rotation; var size = camera.orthographicSize;
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.enabled).ToArray();
            try
            {
                foreach (var canvas in canvases) canvas.enabled = false;
                camera.transform.SetPositionAndRotation(before.position, before.rotation); camera.orthographicSize = before.orthographicSize;
                var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("PolarityBrawl.Editor.SourceCampaignEvidence")).First(t => t != null);
                type.GetMethod("Capture").Invoke(null, new object[] { camera, 1280, 720, Path.Combine(output, source.LevelId + "-technical-after.png") });
                File.WriteAllText(Path.Combine(output, source.LevelId + "-technical-after.json"), JsonUtility.ToJson(new TechnicalCamera
                { position = camera.transform.position, rotation = camera.transform.rotation, orthographicSize = camera.orthographicSize,
                    state = "Matched saved technical BEFORE camera; native map plus saved additions; HUD excluded in both",
                    sceneSha256 = SceneHash(source.gameObject.scene.path), beforeReceipt = path }, true));
            }
            finally
            {
                camera.transform.SetPositionAndRotation(position, rotation); camera.orthographicSize = size;
                foreach (var canvas in canvases) if (canvas != null) canvas.enabled = true;
            }
        }

        private void Add(string level, string req, string action, string expected, bool passed, string actual)
        {
            report.rows.RemoveAll(r => r.id == level + "-" + req);
            report.rows.Add(new Row { id = level + "-" + req, levelId = level, action = action, expected = expected, actual = actual,
                evidence = output, responsible = "root mandatorybot", status = passed ? "ПРОЙДЕНО" : "НЕ ПРОЙДЕНО" });
            Debug.Log("PB_SOURCE_BOT " + level + " " + req + " " + passed + " " + actual);
            Write();
        }
        private void Block(string level, string req, string expected, string actual)
        {
            report.rows.RemoveAll(r => r.id == level + "-" + req);
            report.rows.Add(new Row
            { id = level + "-" + req, levelId = level, action = "Dependent real scenario unavailable", expected = expected, actual = actual,
                evidence = output, responsible = "root mandatorybot", status = "ЗАБЛОКИРОВАНО" });
        }
        private void Write() => File.WriteAllText(Path.Combine(output, "results.json"), JsonUtility.ToJson(report, true));

        [Serializable] private sealed class Report { public string createdUtc, environment, profile; public List<Row> rows = new List<Row>(); }
        [Serializable] private sealed class Row { public string id, levelId, action, expected, actual, evidence, responsible, status; }
        [Serializable] private sealed class CaptureLog { public CaptureRecord[] rows; }
        [Serializable] private sealed class BodyPoses { public BodyPose[] rows; }
        [Serializable] private sealed class BodyPose { public string id, state; public bool active; public Vector3 position, velocity, scale, boundsCenter, boundsSize; public Quaternion rotation; public float requiredDiameter; }
        [Serializable] private sealed class CaptureRecord { public string id; public int generation, valueHU, points, size; public float simulationTime, y; public Vector3 motor; public bool cargo, bundledCargo; }
        [Serializable] private sealed class FrameState { public string level, state, phase, nativeSceneSha256, sourceSceneSha256; public float simulationTime, orthographicSize; public int points, size; public Vector3 motor, cameraPosition; public Quaternion cameraRotation; public BodyPose tower; }
        [Serializable] private sealed class TechnicalCamera { public Vector3 position; public Quaternion rotation; public float orthographicSize; public string state, sceneSha256, beforeReceipt; }

        private sealed class FileStore : ILocalSettingsStore
        {
            private readonly string path;
            private readonly Dictionary<string, string> values;
            public FileStore(string path)
            {
                this.path = path; values = new Dictionary<string, string>();
                if (File.Exists(path)) foreach (var row in JsonUtility.FromJson<StorePayload>(File.ReadAllText(path)).rows) values[row.key] = row.value;
            }
            public bool HasKey(string key) => values.ContainsKey(key);
            public string ReadString(string key) => values.TryGetValue(key, out var value) ? value : "";
            public float ReadFloat(string key) => float.TryParse(ReadString(key), out var value) ? value : 1;
            public void WriteString(string key, string value) => values[key] = value;
            public void DeleteKey(string key) => values.Remove(key);
            public void Flush() => File.WriteAllText(path, JsonUtility.ToJson(new StorePayload { rows = values.Select(v => new StoreRow { key = v.Key, value = v.Value }).ToArray() }, true));
        }
        [Serializable] private sealed class StorePayload { public StoreRow[] rows; }
        [Serializable] private sealed class StoreRow { public string key, value; }
    }

    internal static class SourceCampaignBatchProfileIsolation
    {
        // Runs after the production subsystem reset and before profile bootstrap/fixture SetUp.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Install()
        {
            var store = SourceCampaignFiveLevelBotTests.CreateBatchRegressionStore();
            if (store == null) return;
            PlayerProfileService.ResetForTests(store);
            // Legacy traffic fixtures explicitly load Downtown but Start honors a persisted map.
            // Select the map in the isolated fixture profile; preserve the owner's fresh Start default.
            PlayerProfileService.SetSelection(null, "downtown");
            SceneManager.sceneLoaded -= SelectLoadedNativeMap;
            SceneManager.sceneLoaded += SelectLoadedNativeMap;
            Debug.Log("PB_SOURCE_BATCH_PROFILE_ISOLATED selectedArena=downtown before scene bootstrap and native fixture setup");
        }

        private static void SelectLoadedNativeMap(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            var id = scene.path == CityMapSceneCatalog.DowntownScenePath ? "downtown" :
                scene.path == CityMapSceneCatalog.GrandDistrictsScenePath ? "grand-districts" : null;
            if (id == null) return;
            // A direct fixture scene load is its explicit selection in the isolated profile.
            PlayerProfileService.SetSelection(null, id);
            Debug.Log("PB_SOURCE_BATCH_NATIVE_FIXTURE_SELECTION " + id);
        }
    }

    [DefaultExecutionOrder(-5000)]
    public sealed class SourceCampaignBotMotor : MonoBehaviour
    {
        public PolarityArenaSession Session;
        public SourceCampaignSceneSession Source;
        public RuntimeCollectibleBody Target;
        public readonly List<SourceCargoRelease> Releases = new List<SourceCargoRelease>();
        public readonly List<SourceNavigationSample> Samples = new List<SourceNavigationSample>();
        private readonly List<Vector3> section = new List<Vector3>();
        private float nextNavigationSample;
        private RuntimeCollectibleBody[] cargo;
        private readonly HashSet<string> held = new HashSet<string>();
        private readonly HashSet<string> reported = new HashSet<string>();
        private float nextCargoSample;
        private float nextFallingSearch;
        private RuntimeCollectibleBody fallingTarget;
        private readonly Dictionary<string, float> firstObservedFall = new Dictionary<string, float>();
        public void BindCargo()
        {
            cargo = Session.CollectibleBodies.Where(b => b.CargoCarrier != null).ToArray();
            held.Clear(); reported.Clear(); Releases.Clear(); Samples.Clear(); nextCargoSample = nextNavigationSample = nextFallingSearch = 0;
            fallingTarget = null;
            firstObservedFall.Clear();
            foreach (var b in cargo) if (b.IsTransportCarried) held.Add(b.StableInstanceId);
        }
        // A map-aware movement script avoids partial contact with the two wide native
        // stands until genuine score growth reaches Size11. No body/game state is set.
        private bool PercentageGoal => Source != null && (Source.LevelId == "L004" || Source.LevelId == "L005");
        private static bool Stand(RuntimeCollectibleBody b) => b.StableInstanceId == "st-prop-22" || b.StableInstanceId == "st-prop-24";
        public bool IsPriorityStand(RuntimeCollectibleBody b) => PercentageGoal && Source.SizeIndex >= 11 && Stand(b);
        private List<Rect> StandObstacles()
        {
            var result = new List<Rect>();
            if (!PercentageGoal || Source.SizeIndex >= 11) return result;
            var margin = Session.VisibleOpeningDiameter * .5f + 2f;
            foreach (var b in Source.Objectives.Where(b => Stand(b) && !Source.IsObjectiveCaptured(b) && b.gameObject.activeInHierarchy))
            {
                var bounds = b.VisibleWorldBounds;
                if (bounds.max.y < Session.WorkshopSupportY) continue;
                result.Add(Rect.MinMaxRect(bounds.min.x - margin, bounds.min.z - margin, bounds.max.x + margin, bounds.max.z + margin));
            }
            return result;
        }
        public bool ApproachIsSafe(RuntimeCollectibleBody b) => !StandObstacles().Any(r => r.Contains(new Vector2(b.Body.position.x, b.Body.position.z)));
        private static bool SegmentCrosses(Vector2 a, Vector2 b, Rect rectangle)
        {
            var delta = b - a; var low = 0f; var high = 1f;
            for (var axis = 0; axis < 2; axis++)
            {
                var start = axis == 0 ? a.x : a.y; var change = axis == 0 ? delta.x : delta.y;
                var minimum = axis == 0 ? rectangle.xMin : rectangle.yMin; var maximum = axis == 0 ? rectangle.xMax : rectangle.yMax;
                if (Mathf.Abs(change) < .00001f) { if (start < minimum || start > maximum) return false; continue; }
                var enter = (minimum - start) / change; var leave = (maximum - start) / change;
                low = Mathf.Max(low, Mathf.Min(enter, leave)); high = Mathf.Min(high, Mathf.Max(enter, leave));
                if (low > high) return false;
            }
            return true;
        }
        private Vector3 DetourAim(Vector3 goal)
        {
            var obstacles = StandObstacles();
            if (obstacles.Count == 0) return goal;
            var start = new Vector2(Session.AperturePosition.x, Session.AperturePosition.z);
            var end = new Vector2(goal.x, goal.z);
            if (!obstacles.Any(r => SegmentCrosses(start, end, r))) return goal;
            // Visibility graph of the actual expanded stand bounds. Waypoints stay on
            // the native support surface and are followed by ordinary motor intent.
            var nodes = new List<Vector2> { start, end };
            var support = UnityEngine.Object.FindFirstObjectByType<ArenaSceneBindings>().supportCollider.bounds;
            var inset = Session.VisibleOpeningDiameter * .5f + .08f;
            foreach (var r in obstacles)
                foreach (var point in new[] { new Vector2(r.xMin - .15f, r.yMin - .15f), new Vector2(r.xMin - .15f, r.yMax + .15f),
                    new Vector2(r.xMax + .15f, r.yMin - .15f), new Vector2(r.xMax + .15f, r.yMax + .15f) })
                    if (point.x >= support.min.x + inset && point.x <= support.max.x - inset &&
                        point.y >= support.min.z + inset && point.y <= support.max.z - inset && !obstacles.Any(o => o.Contains(point))) nodes.Add(point);
            var distance = Enumerable.Repeat(float.PositiveInfinity, nodes.Count).ToArray(); var previous = Enumerable.Repeat(-1, nodes.Count).ToArray();
            var visited = new bool[nodes.Count]; distance[0] = 0;
            for (var step = 0; step < nodes.Count; step++)
            {
                var current = -1;
                for (var i = 0; i < nodes.Count; i++) if (!visited[i] && (current < 0 || distance[i] < distance[current])) current = i;
                if (current < 0 || float.IsPositiveInfinity(distance[current]) || current == 1) break;
                visited[current] = true;
                for (var i = 1; i < nodes.Count; i++)
                {
                    if (visited[i] || obstacles.Any(r => SegmentCrosses(nodes[current], nodes[i], r))) continue;
                    var candidate = distance[current] + Vector2.Distance(nodes[current], nodes[i]);
                    if (candidate < distance[i]) { distance[i] = candidate; previous[i] = current; }
                }
            }
            if (previous[1] < 0) return Session.AperturePosition;
            var next = 1;
            while (previous[next] > 0) next = previous[next];
            return new Vector3(nodes[next].x, goal.y, nodes[next].y);
        }
        private void FixedUpdate()
        {
            if (Session == null || !Session.GameplaySimulationActive || Target == null) return;
            if (Time.fixedTime >= nextCargoSample)
            {
                nextCargoSample = Time.fixedTime + .2f;
                foreach (var b in cargo)
                {
                    if (b.IsTransportCarried) held.Add(b.StableInstanceId);
                    else if (held.Contains(b.StableInstanceId) && !reported.Contains(b.StableInstanceId) &&
                        b.gameObject.activeInHierarchy && !b.Body.isKinematic && b.Body.useGravity && b.Body.linearVelocity.y < -.1f)
                    {
                        reported.Add(b.StableInstanceId);
                        Releases.Add(new SourceCargoRelease { id = b.StableInstanceId, generation = b.Generation,
                            simulationTime = Time.fixedTime, position = b.Body.position, velocity = b.Body.linearVelocity,
                            gravity = b.Body.useGravity, kinematic = b.Body.isKinematic, state = b.State.ToString() });
                    }
                }
            }
            if (Time.fixedTime >= nextFallingSearch)
            {
                nextFallingSearch = Time.fixedTime + .2f;
                var vicinity = Session.VisibleOpeningDiameter * .5f;
                foreach (var body in Source.Objectives)
                    if ((body.State == CaptureLifecycleState.Falling || body.State == CaptureLifecycleState.RimContact &&
                         body.Body.linearVelocity.y < -.2f && body.VisibleWorldBounds.min.y < Session.WorkshopSupportY - .035f) &&
                        !firstObservedFall.ContainsKey(body.StableInstanceId))
                        firstObservedFall.Add(body.StableInstanceId, Time.fixedTime);
                fallingTarget = Source.Objectives.Where(b => !Source.IsObjectiveCaptured(b) && b.gameObject.activeInHierarchy &&
                        (b.State == CaptureLifecycleState.Falling || b.State == CaptureLifecycleState.RimContact &&
                         b.Body.linearVelocity.y < -.2f && b.VisibleWorldBounds.min.y < Session.WorkshopSupportY - .035f) &&
                        b.IsCaptureEligible(Session.VisibleOpeningDiameter) &&
                        b.VisibleWorldBounds.max.y >= Session.WorkshopSupportY - Session.VisibleOpeningDiameter &&
                        (Time.fixedTime - firstObservedFall[b.StableInstanceId] < 10f || b.Body.linearVelocity.y < -.25f) &&
                        new Vector2(b.Body.position.x - Session.AperturePosition.x, b.Body.position.z - Session.AperturePosition.z).sqrMagnitude < vicinity * vicinity)
                    .OrderBy(b => (b.Body.position - Session.AperturePosition).sqrMagnitude).FirstOrDefault();
            }
            var steer = fallingTarget != null && !Source.IsObjectiveCaptured(fallingTarget) ? fallingTarget : Target;
            if (Source.IsObjectiveCaptured(steer)) { Session.SetMoveIntentOverride(Vector2.zero); return; }
            // Aim at actual near-floor geometry. Following the roof of a leaning tower
            // pulls the opening away from its base and strands the physical body.
            var aim = steer.Body.position;
            steer.WorkshopCopySection(Session.WorkshopSupportY, section);
            if (section.Count > 0)
            {
                var bounds = new Bounds(section[0], Vector3.zero);
                foreach (var point in section) bounds.Encapsulate(point);
                aim = bounds.center;
            }
            aim = DetourAim(aim);
            var delta = aim - Session.AperturePosition;
            // Travel at real full input, brake at the target, and finish nearby physical falls
            // before travelling on. No body pose, ledger or lifecycle state is changed.
            var intent = Vector2.ClampMagnitude(new Vector2(delta.x, delta.z) / 2f, 1f);
            Session.SetMoveIntentOverride(intent);
            if (Time.fixedTime >= nextNavigationSample)
            {
                nextNavigationSample = Time.fixedTime + .5f;
                Samples.Add(new SourceNavigationSample { id = steer.StableInstanceId, simulationTime = Time.fixedTime,
                    state = steer.State.ToString(), motor = Session.AperturePosition, body = steer.Body.position,
                    aim = aim, intent = intent, eligible = steer.IsCaptureEligible(Session.VisibleOpeningDiameter),
                    sectionFits = steer.IsSurfaceSectionInsideAperture(Session.AperturePosition,
                        Session.VisibleOpeningDiameter * .5f, Session.WorkshopSupportY), sectionPoints = section.Count });
            }
        }
    }

    [Serializable] public sealed class SourceCargoRelease
    { public string id, state; public int generation; public float simulationTime; public Vector3 position, velocity; public bool gravity, kinematic; }
    [Serializable] public sealed class CargoReleases { public SourceCargoRelease[] rows; }

    [Serializable] public sealed class SourceNavigationSample
    { public string id, state; public float simulationTime; public Vector3 motor, body, aim; public Vector2 intent; public bool eligible, sectionFits; public int sectionPoints; }
    [Serializable] public sealed class SourceNavigationLog { public SourceNavigationSample[] rows; }

    public sealed class SourceCampaignAudioProbe : MonoBehaviour
    {
        private readonly List<float> samples = new List<float>();
        private int channels = 2;
        public int SampleCount { get { lock (samples) return samples.Count; } }
        public float Peak { get { lock (samples) return samples.Count == 0 ? 0 : samples.Max(v => Mathf.Abs(v)); } }
        private void OnAudioFilterRead(float[] data, int channelCount)
        {
            lock (samples) { channels = channelCount; if (samples.Count < 48000 * 2 * 90) samples.AddRange(data); }
        }
        public bool Save(string path)
        {
            lock (samples)
            {
                if (samples.Count == 0 || samples.All(v => Mathf.Abs(v) < .00001f)) return false;
                using (var writer = new BinaryWriter(File.Create(path)))
                {
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + samples.Count * 2);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)channels);
                    writer.Write(AudioSettings.outputSampleRate); writer.Write(AudioSettings.outputSampleRate * channels * 2); writer.Write((short)(channels * 2)); writer.Write((short)16);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(samples.Count * 2);
                    foreach (var value in samples) writer.Write((short)(Mathf.Clamp(value, -1, 1) * 32767));
                }
                return true;
            }
        }
    }
}
#endif
