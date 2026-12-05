using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Runtime;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    [Serializable]
    sealed class M5CompletionResultPack
    {
        public List<WorkshopTrialResult> results = new();
    }

    [Serializable]
    sealed class M5CompletionState
    {
        public int schema = 4;
        public string candidateCommit;
        public string baseCommit;
        public string unityVersion;
        public string startedUtc;
        public string finishedUtc;
        public string phase = "SETUP";
        public long phaseStartedUtcTicks;
        public string outputRoot;
        public string sourceScenePath;
        public string houseId;
        public string houseName;
        public string characterId;
        public string characterName;
        public int characterBoneCount;
        public bool parityIncludesHouseAndCharacter;
        public List<string> selectedIds = new();
        public List<string> selectedNames = new();
        public string scenario;
        public int seed = 620900;
        public float limit = .6f;
        public bool oldSawRunning;
        public bool visualSawRunning;
        public bool replaySawRunning;
        public bool controlSawRunning;
        public string oldResultsJson;
        public string visualResultsJson;
        public string replayBaselineJson;
        public bool parityInput;
        public bool parityOutcome;
        public bool replayInput;
        public bool replayOutcome;
        public bool movingPose;
        public bool returnVisible;
        public bool pauseVerified;
        public bool stepVerified;
        public bool resetVerified;
        public bool cancelVerified;
        public int controlResultCount;
        public int stepTicksBefore;
        public int stepTicksAfter;
        public bool postSaveSawRunning;
        public bool postSaveReplaySawRunning;
        public int postSaveResultCount;
        public string postSaveResultJson;
        public bool postSaveReplayInput;
        public bool postSaveReplayOutcome;
        public bool fullHouseCycleVerified;
        public string sourceHashBefore;
        public string sourceHashAfter;
        public string fingerprintBefore;
        public string fingerprintAfter;
        public string cacheRevisionBefore;
        public string cacheRevisionAfter;
        public int profileRevisionBefore;
        public int profileRevisionAfter;
        public bool staleVerified;
        public string saveStatus;
        public List<string> screenshots = new();
        public bool success;
        public string failure;
    }

    /// <summary>
    /// Task-owned acceptance orchestration. The runner only drives the existing UGUI,
    /// edit-mode bridges and Workshop APIs; its file state is QA bookkeeping, not product state.
    /// </summary>
    [InitializeOnLoad]
    public static class MapEditorAdminM5CompletionRunner
    {
        const string RunEnvironment = "PB_M5_ACCEPTANCE_RUN";
        const string EvidenceEnvironment = "PB_M5_EVIDENCE_ROOT";
        const string CandidateEnvironment = "PB_M5_CANDIDATE_SHA";
        const string BaseEnvironment = "PB_M5_BASE_SHA";
        const double PhaseTimeoutSeconds = 150d;
        static bool ticking;
        static M5CompletionState state;

        static MapEditorAdminM5CompletionRunner()
        {
            Arm();
        }

        public static void Begin()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("M5 completion runner must begin in Edit Mode.");
            string root = EvidenceRoot();
            Directory.CreateDirectory(Path.Combine(root, "runtime"));
            string candidate = Environment.GetEnvironmentVariable(CandidateEnvironment);
            string baseline = Environment.GetEnvironmentVariable(BaseEnvironment);
            if (string.IsNullOrWhiteSpace(candidate))
                throw new InvalidOperationException(CandidateEnvironment + " is required.");
            if (string.IsNullOrWhiteSpace(baseline))
                throw new InvalidOperationException(BaseEnvironment + " is required.");
            state = new M5CompletionState
            {
                candidateCommit = candidate,
                baseCommit = baseline,
                unityVersion = Application.unityVersion,
                startedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                outputRoot = root,
                phase = "SETUP",
                phaseStartedUtcTicks = DateTime.UtcNow.Ticks
            };
            SaveState();
            Arm();
            Debug.Log("M5_COMPLETION_BEGIN " + StatePath());
        }

        static void Arm()
        {
            if (!string.Equals(Environment.GetEnvironmentVariable(RunEnvironment), "1",
                    StringComparison.Ordinal)) return;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            EditorApplication.playModeStateChanged += PlayModeChanged;
        }

        static void PlayModeChanged(PlayModeStateChange change)
        {
            Debug.Log("M5_COMPLETION_MODE " + change);
            Arm();
        }

        static void Tick()
        {
            if (ticking || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            ticking = true;
            try
            {
                state ??= LoadState();
                if (state == null || state.success || !string.IsNullOrEmpty(state.failure)) return;
                if (DateTime.UtcNow.Ticks - state.phaseStartedUtcTicks >
                    TimeSpan.FromSeconds(PhaseTimeoutSeconds).Ticks)
                    throw new TimeoutException("M5 acceptance phase timed out: " + state.phase);

                switch (state.phase)
                {
                    case "SETUP": SetupAndStartOldWorkshop(); break;
                    case "OLD_RUNNING": WatchOldWorkshop(); break;
                    case "OLD_EXITING": EnterVisualAdmin(); break;
                    case "VISUAL_WAIT": ActivateVisualAdmin(); break;
                    case "VISUAL_CONFIGURE": ConfigureAndStartVisualBatch(); break;
                    case "VISUAL_BATCH": WatchVisualBatch(); break;
                    case "REPLAY_RUNNING": WatchReplay(); break;
                    case "RETURN_AFTER_REPLAY": StartControlRun(); break;
                    case "CONTROL_RUNNING": PauseControlRun(); break;
                    case "CONTROL_PAUSED": StepControlRun(); break;
                    case "CONTROL_STEPPING": FinishControlChecks(); break;
                    case "RETURN_AFTER_CONTROLS": SaveChangedProfile(); break;
                    case "SAVE_RUNNING": VerifySaveAndStale(); break;
                    case "POST_SAVE_TRIAL": WatchPostSaveTrial(); break;
                    case "POST_SAVE_REPLAY": WatchPostSaveReplay(); break;
                    default: throw new InvalidOperationException("Unknown M5 acceptance phase: " + state.phase);
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
            finally
            {
                ticking = false;
            }
        }

        static void SetupAndStartOldWorkshop()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                "Setup requires Edit Mode.");
            MapEditorAdminM1State.ClearAll();
            MapEditorAdminM3State.ClearAll();
            MapEditorAdminM4State.ClearAll();
            MapEditorAdminM4Workspace.Clear();
            MapEditorAdminM5State.ClearAll();
            WorkshopJournal.Clear();
            WorkshopWriteLease.Release(MapEditorAdminM1Controller.WriterOwner);
            ClearTrialData();
            MapEditorAdminM1Bootstrap.RebuildScene();

            var scene = SceneManager.GetActiveScene();
            var bodies = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .Where(x => x != null && x.gameObject.activeInHierarchy &&
                            x.GetComponent<Rigidbody>() != null &&
                            x.GetComponentsInChildren<Collider>(true).Any(c => c.enabled))
                .OrderByDescending(x => x.name.IndexOf("House", StringComparison.OrdinalIgnoreCase) >= 0)
                .ThenBy(x => x.name, StringComparer.Ordinal)
                .ToArray();
            Require(bodies.Length >= 2, "Acceptance fixture requires at least two production bodies.");
            var house = bodies.FirstOrDefault(x =>
                x.name.IndexOf("House", StringComparison.OrdinalIgnoreCase) >= 0) ?? bodies[0];
            var character = bodies.FirstOrDefault(x => x != house && IsSkeletalCharacter(x.gameObject));
            Require(character != null,
                "Acceptance fixture requires a real skinned/skeletal character for M5-H parity.");
            int characterBoneCount = WorkshopAnimation.EditableBones(character.gameObject).Length;
            Require(characterBoneCount > 0,
                "M5-H parity character has no editable SkinnedMeshRenderer bones.");
            state.sourceScenePath = scene.path;
            state.houseId = house.StableInstanceId;
            state.houseName = house.name;
            state.characterId = character.StableInstanceId;
            state.characterName = character.name;
            state.characterBoneCount = characterBoneCount;
            state.parityIncludesHouseAndCharacter = true;
            state.selectedIds = new List<string> { house.StableInstanceId, character.StableInstanceId };
            state.selectedNames = new List<string> { house.name, character.name };
            state.scenario = WorkshopTrials.ScenarioNames.FirstOrDefault(x =>
                string.Equals(x, "Центр · большое отверстие", StringComparison.Ordinal)) ??
                throw new InvalidOperationException(
                    "The required center/large-opening parity scenario is unavailable.");

            string hash = WorkshopPaths.FileHash(state.sourceScenePath);
            var before = MapEditorAdminM5SourceScanner.CaptureObject(house.gameObject,
                state.sourceScenePath, hash);
            state.sourceHashBefore = hash;
            state.fingerprintBefore = before.objectFingerprint;
            state.cacheRevisionBefore = before.cacheRevision;
            state.profileRevisionBefore = before.profileRevision;
            SaveSelectionDraft(hash);

            var roots = state.selectedIds.Select(id => FindBody(scene, id).gameObject).ToArray();
            WorkshopTrials.ConfigureVisualAdmin(new[] { state.scenario }, state.seed,
                state.limit, 0f);
            SetPhase("OLD_RUNNING");
            WorkshopTrials.StartMany(roots, true, false);
        }

        static void WatchOldWorkshop()
        {
            if (!EditorApplication.isPlaying) return;
            if (WorkshopTrials.Running)
            {
                if (!state.oldSawRunning)
                {
                    state.oldSawRunning = true;
                    SaveState();
                }
                return;
            }
            if (!state.oldSawRunning) return;

            Require(WorkshopTrials.Results.Count == state.selectedIds.Count,
                "Old Workshop selected batch returned an unexpected result count.");
            AssertNoFalsePass(WorkshopTrials.Results, "old Workshop batch");
            state.oldResultsJson = Pack(WorkshopTrials.Results);
            SetPhase("OLD_EXITING");
            EditorApplication.ExitPlaymode();
        }

        static void EnterVisualAdmin()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            string hash = WorkshopPaths.FileHash(state.sourceScenePath);
            SaveSelectionDraft(hash);
            SetPhase("VISUAL_WAIT");
            MapEditorAdminM1Bootstrap.OpenM1();
        }
        static void ActivateVisualAdmin()
        {
            if (!EditorApplication.isPlaying || !ButtonAvailable("M5 Mode")) return;
            Require(MapEditorAdminM3Controller.SelectedIds.Length >= 2,
                "Visual Admin lost the selected batch before M5 activation.");
            Click("M5 Mode");
            SetPhase("VISUAL_CONFIGURE");
        }

        static void ConfigureAndStartVisualBatch()
        {
            if (!EditorApplication.isPlaying || !MapEditorAdminM5Controller.Active) return;
            Click("M5 Tab Trials");
            var plan = MapEditorAdminM5Controller.plan ??
                       throw new InvalidOperationException("M5 plan is unavailable after activation.");
            for (int i = 0; i < WorkshopTrials.ScenarioNames.Count; i++)
            {
                string candidate = WorkshopTrials.ScenarioNames[i];
                bool shouldSelect = string.Equals(candidate, state.scenario, StringComparison.Ordinal);
                bool selected = plan.selectedScenarios.Contains(candidate);
                if (selected != shouldSelect) Click("M5 Scenario " + i);
            }
            Input("M5 Trial Seed", state.seed.ToString(CultureInfo.InvariantCulture));
            Input("M5 Trial Limit", state.limit.ToString(CultureInfo.InvariantCulture));
            Input("M5 Trial Opening", "0");
            if (plan.trialIsolated) Click("M5 Trial Isolated");
            if (plan.fixedPose) Click("M5 Trial Fixed");
            state.movingPose = !MapEditorAdminM5Controller.plan.fixedPose;
            Require(state.movingPose, "Selected batch did not use MOVING POSE.");
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/1440x900", "01-authoring-before-batch.png", 1440, 900));
            SetPhase("VISUAL_BATCH");
            Click("M5 Trial Batch");
        }
        static void WatchVisualBatch()
        {
            if (!EditorApplication.isPlaying || !MapEditorAdminM5State.TrialPresentation) return;
            if (WorkshopTrials.Running)
            {
                if (!state.visualSawRunning)
                {
                    state.visualSawRunning = true;
                    SaveState();
                }
                return;
            }
            if (!state.visualSawRunning) return;

            Require(WorkshopTrials.Results.Count == state.selectedIds.Count,
                "Visual Admin selected batch returned an unexpected result count.");
            AssertNoFalsePass(WorkshopTrials.Results, "Visual Admin selected batch");
            state.visualResultsJson = Pack(WorkshopTrials.Results);
            CompareOldAndVisual();
            Click("M5 Tab Results");
            state.returnVisible = ButtonAvailable("M5 Return To Authoring");
            Require(state.returnVisible,
                "Trial/Results did not expose the visible return-to-authoring action.");
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/620x900", "02-selected-batch-results-return-visible.png", 620, 900));
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/1440x900", "02-selected-batch-results-return-visible.png", 1440, 900));

            int guard = WorkshopTrials.Results.Count + 1;
            while (MapEditorAdminM5Controller.SelectedResult?.bodyId != state.houseId && guard-- > 0)
                Click("M5 Result Next");
            var baseline = MapEditorAdminM5Controller.SelectedResult ??
                           throw new InvalidOperationException("No selected result is available for replay.");
            Require(baseline.bodyId == state.houseId,
                "Could not navigate to the house result through Results UI.");
            state.replayBaselineJson = JsonUtility.ToJson(baseline);
            SetPhase("REPLAY_RUNNING");
            Click("M5 Result Replay");
        }
        static void WatchReplay()
        {
            if (!EditorApplication.isPlaying || !MapEditorAdminM5State.TrialPresentation) return;
            if (WorkshopTrials.Running)
            {
                if (!state.replaySawRunning)
                {
                    state.replaySawRunning = true;
                    SaveState();
                }
                return;
            }
            if (!state.replaySawRunning) return;
            Require(WorkshopTrials.Results.Count == 1,
                "Replay did not produce exactly one real result.");
            AssertNoFalsePass(WorkshopTrials.Results, "Visual Admin replay");
            var baseline = JsonUtility.FromJson<WorkshopTrialResult>(state.replayBaselineJson);
            var replay = WorkshopTrials.Results[0];
            state.replayInput = WorkshopTrials.SameNormalizedInput(baseline, replay);
            state.replayOutcome = WorkshopTrials.SameNormalizedOutcome(baseline, replay);
            Require(state.replayInput && state.replayOutcome,
                "Replay did not match the stored normalized conditions/outcome.");
            Click("M5 Tab Results");
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/1440x900", "03-replay-matched-return-visible.png", 1440, 900));
            SetPhase("RETURN_AFTER_REPLAY");
            Click("M5 Return To Authoring");
        }

        static void StartControlRun()
        {
            if (!AuthoringReadyAfterReturn()) return;
            Require(WorkshopWriteLease.ActiveOwner == MapEditorAdminM1Controller.WriterOwner,
                "Return did not restore the existing Visual Admin writer lease.");
            Click("M5 Tab Trials");
            Input("M5 Trial Limit", "5");
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/620x900", "04-returned-to-authoring.png", 620, 900));
            SetPhase("CONTROL_RUNNING");
            Click("M5 Trial Run");
        }
        static void PauseControlRun()
        {
            if (!EditorApplication.isPlaying || !MapEditorAdminM5State.TrialPresentation) return;
            if (!WorkshopTrials.Running || WorkshopTrials.ActiveResult == null) return;
            if (WorkshopTrials.ActiveResult.ticks < 2) return;
            state.controlSawRunning = true;
            Click("M5 Trial Pause");
            state.pauseVerified = EditorApplication.isPaused;
            Require(state.pauseVerified, "Pause UI did not pause the editor simulation.");
            SetPhase("CONTROL_PAUSED");
        }

        static void StepControlRun()
        {
            if (!EditorApplication.isPlaying || !EditorApplication.isPaused) return;
            _ = WorkshopTrials.ActiveResult ??
                throw new InvalidOperationException("Control trial lost its active result before Step.");
            var session = WorkshopWorld.Session(SceneManager.GetActiveScene()) ??
                          throw new InvalidOperationException("Control trial lost its gameplay session before Step.");
            state.stepTicksBefore = session.WorkshopFixedTickCount;
            Click("M5 Trial Step");
            SetPhase("CONTROL_STEPPING");
        }

        static void FinishControlChecks()
        {
            if (!EditorApplication.isPlaying || !EditorApplication.isPaused || WorkshopTrials.StepPending) return;
            var session = WorkshopWorld.Session(SceneManager.GetActiveScene()) ??
                          throw new InvalidOperationException("Control trial lost its gameplay session after Step.");
            state.stepTicksAfter = session.WorkshopFixedTickCount;
            state.stepVerified = state.stepTicksAfter - state.stepTicksBefore == 1 &&
                                 WorkshopTrials.StatusMessage != null &&
                                 WorkshopTrials.StatusMessage.IndexOf("ровно один", StringComparison.OrdinalIgnoreCase) >= 0;
            Require(state.stepVerified,
                $"Step did not produce exactly one real physics tick: {state.stepTicksBefore} -> {state.stepTicksAfter}.");

            Click("M5 Trial Cancel");
            Require(!WorkshopTrials.Running && WorkshopTrials.Results.Count > 0,
                "Cancel did not terminate the active trial.");
            var cancelled = WorkshopTrials.Results.Last();
            state.cancelVerified = WorkshopTrials.EffectiveStatus(cancelled) == "CANCELLED" &&
                                   !WorkshopTrials.IsTruthfulPass(cancelled);
            Require(state.cancelVerified, "Cancel produced a false or non-CANCELLED result.");

            state.controlResultCount = WorkshopTrials.Results.Count;
            Click("M5 Trial Reset");
            state.resetVerified = WorkshopTrials.Results.Count == state.controlResultCount &&
                                  WorkshopTrials.Results.All(x =>
                                      WorkshopTrials.EffectiveStatus(x) != "PASS" ||
                                      WorkshopTrials.IsTruthfulPass(x));
            Require(state.resetVerified, "Reset appended a result or produced a false PASS.");
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/620x900", "05-pause-step-reset-cancel.png", 620, 900));
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/1440x900", "05-pause-step-reset-cancel.png", 1440, 900));
            SetPhase("RETURN_AFTER_CONTROLS");
            Click("M5 Return To Authoring");
        }

        static void SaveChangedProfile()
        {
            if (!AuthoringReadyAfterReturn()) return;
            var plan = MapEditorAdminM5Controller.plan ??
                       throw new InvalidOperationException("M5 plan is unavailable before real Save.");
            var catalogue = MapEditorAdminM5Controller.catalogue ??
                            throw new InvalidOperationException("M5 catalogue is unavailable before real Save.");
            var snapshot = catalogue.Find(state.houseId) ??
                           throw new InvalidOperationException("House snapshot is missing before Save.");
            state.sourceHashBefore = WorkshopPaths.FileHash(plan.sourceScenePath);
            state.fingerprintBefore = snapshot.objectFingerprint;
            state.cacheRevisionBefore = snapshot.cacheRevision;
            state.profileRevisionBefore = snapshot.profileRevision;

            int guard = Math.Max(WorkshopTrials.Results.Count + 1, 2);
            while (MapEditorAdminM5Controller.SelectedResult?.bodyId != state.houseId && guard-- > 0)
                Click("M5 Result Next");
            Require(MapEditorAdminM5Controller.SelectedResult?.bodyId == state.houseId,
                "No current house result exists for the STALE check.");
            Require(!MapEditorAdminM5Controller.SelectedResultStale(),
                "Result was already stale before changing the source/profile/cache.");

            Click("M5 Tab Physics");
            float changedMass = plan.physicsDraft.mass + 1.25f;
            Input("M5 Physics Mass", changedMass.ToString(CultureInfo.InvariantCulture));
            Require(MapEditorAdminM5Controller.Dirty, "Physics input did not create an M5 draft.");
            SetPhase("SAVE_RUNNING");
            Click("M1 Save");
        }
        static void VerifySaveAndStale()
        {
            if (!AuthoringReadyAfterReturn()) return;
            var save = MapEditorAdminM5State.LoadResult() ??
                       throw new InvalidOperationException("M5 save result is missing after resume.");
            state.saveStatus = save.status;
            Require(save.status == "SAVED", "Real M5 Save failed: " + save.status + " · " + save.message);
            var plan = MapEditorAdminM5Controller.plan ??
                       throw new InvalidOperationException("M5 plan is missing after Save.");
            var catalogue = MapEditorAdminM5Controller.catalogue ??
                            throw new InvalidOperationException("M5 catalogue is missing after Save.");
            var snapshot = catalogue.Find(state.houseId) ??
                           throw new InvalidOperationException("House snapshot is missing after Save.");

            state.sourceHashAfter = WorkshopPaths.FileHash(plan.sourceScenePath);
            state.fingerprintAfter = snapshot.objectFingerprint;
            state.cacheRevisionAfter = snapshot.cacheRevision;
            state.profileRevisionAfter = snapshot.profileRevision;
            Require(state.sourceHashAfter != state.sourceHashBefore,
                "Real Save did not change the source scene hash.");
            Require(state.profileRevisionAfter > state.profileRevisionBefore,
                "Real Save did not advance the profile revision.");
            Require(state.fingerprintAfter != state.fingerprintBefore,
                "Real Save did not change the authoritative object fingerprint.");
            Require(state.cacheRevisionAfter != state.cacheRevisionBefore,
                "Real Save did not change the cache/profile revision identity.");
            state.staleVerified = MapEditorAdminM5Controller.SelectedResultStale();
            Require(state.staleVerified,
                "The pre-Save result did not transition to STALE after source/profile/cache change.");

            Click("M5 Tab Results");
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/620x900", "06-saved-result-stale.png", 620, 900));
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/1440x900", "06-saved-result-stale.png", 1440, 900));

            Click("M5 Tab Trials");
            Input("M5 Trial Limit", state.limit.ToString(CultureInfo.InvariantCulture));
            Require(!MapEditorAdminM5Controller.plan.fixedPose,
                "Post-Save house trial unexpectedly left MOVING POSE mode.");
            SetPhase("POST_SAVE_TRIAL");
            Click("M5 Trial Run");
        }

        static void WatchPostSaveTrial()
        {
            if (!EditorApplication.isPlaying || !MapEditorAdminM5State.TrialPresentation) return;
            if (WorkshopTrials.Running)
            {
                if (!state.postSaveSawRunning)
                {
                    state.postSaveSawRunning = true;
                    SaveState();
                }
                return;
            }
            if (!state.postSaveSawRunning) return;

            state.postSaveResultCount = WorkshopTrials.Results.Count;
            Require(state.postSaveResultCount > 0,
                "Post-Save house scenario run produced no real results.");
            AssertNoFalsePass(WorkshopTrials.Results, "post-Save house scenario run");
            Require(WorkshopTrials.Results.All(x => x.bodyId == state.houseId),
                "Post-Save scenario run included a body other than the selected house.");
            Require(WorkshopTrials.Results.All(x => x.sceneHash == state.sourceHashAfter),
                "Post-Save scenario run did not use the newly saved source revision.");
            Require(WorkshopTrials.Results.All(x => x.bodyHash == state.fingerprintAfter),
                "Post-Save scenario run did not use the newly saved profile/cache fingerprint.");
            Click("M5 Tab Results");
            var result = MapEditorAdminM5Controller.SelectedResult ??
                         throw new InvalidOperationException("Post-Save Results UI has no selected house result.");
            Require(result.bodyId == state.houseId,
                "Post-Save Results UI did not select the tested house.");
            Require(!MapEditorAdminM5Controller.SelectedResultStale(),
                "Fresh post-Save result was incorrectly marked STALE.");
            state.postSaveResultJson = JsonUtility.ToJson(Clone(result));
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/620x900", "07-post-save-house-result.png", 620, 900));
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/1440x900", "07-post-save-house-result.png", 1440, 900));
            SetPhase("POST_SAVE_REPLAY");
            Click("M5 Result Replay");
        }

        static void WatchPostSaveReplay()
        {
            if (!EditorApplication.isPlaying || !MapEditorAdminM5State.TrialPresentation) return;
            if (WorkshopTrials.Running)
            {
                if (!state.postSaveReplaySawRunning)
                {
                    state.postSaveReplaySawRunning = true;
                    SaveState();
                }
                return;
            }
            if (!state.postSaveReplaySawRunning) return;

            Require(WorkshopTrials.Results.Count == 1,
                "Post-Save replay did not produce exactly one real result.");
            AssertNoFalsePass(WorkshopTrials.Results, "post-Save house replay");
            var baseline = JsonUtility.FromJson<WorkshopTrialResult>(state.postSaveResultJson);
            var replay = WorkshopTrials.Results[0];
            state.postSaveReplayInput = WorkshopTrials.SameNormalizedInput(baseline, replay);
            state.postSaveReplayOutcome = WorkshopTrials.SameNormalizedOutcome(baseline, replay);
            Require(state.postSaveReplayInput && state.postSaveReplayOutcome,
                "Post-Save house replay did not reproduce the saved normalized input/outcome.");
            Require(replay.sceneHash == state.sourceHashAfter && replay.bodyHash == state.fingerprintAfter,
                "Post-Save replay lost the current source/profile/cache identity.");
            Click("M5 Tab Results");
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/620x900", "08-post-save-house-replay.png", 620, 900));
            state.screenshots.Add(MapEditorAdminM5EvidenceRunner.CaptureComposite(
                "visual/1440x900", "08-post-save-house-replay.png", 1440, 900));
            state.fullHouseCycleVerified = true;
            Complete();
        }

        static void CompareOldAndVisual()
        {
            var oldPack = JsonUtility.FromJson<M5CompletionResultPack>(state.oldResultsJson);
            bool input = true;
            bool outcome = true;
            foreach (var current in WorkshopTrials.Results)
            {
                var prior = oldPack.results.SingleOrDefault(x =>
                    x.bodyId == current.bodyId && x.scenario == current.scenario) ??
                    throw new InvalidOperationException("Old Workshop parity result is missing for " + current.bodyId);
                input &= WorkshopTrials.SameNormalizedInput(prior, current);
                outcome &= WorkshopTrials.SameNormalizedOutcome(prior, current);
            }
            state.parityInput = input;
            state.parityOutcome = outcome;
            Require(input, "Old Workshop and Visual Admin normalized inputs differ.");
            Require(outcome, "Old Workshop and Visual Admin normalized outcomes differ.");
        }

        static bool AuthoringReadyAfterReturn()
        {
            return EditorApplication.isPlaying && !MapEditorAdminM5State.TrialPresentation &&
                   MapEditorAdminM5Controller.Active && ButtonAvailable("M5 Tab Physics");
        }

        static void SaveSelectionDraft(string sourceHash)
        {
            MapEditorAdminM3State.SaveDraft(new MapAdminM3Plan
            {
                scenePath = state.sourceScenePath,
                sourceHash = sourceHash,
                selectedIds = new List<string>(state.selectedIds),
                dirty = false,
                grid = true,
                gridSize = 1f
            });
        }

        internal static bool IsSkeletalCharacter(GameObject root) =>
            root != null && WorkshopAnimation.EditableBones(root).Length > 0;

        static RuntimeCollectibleBody FindBody(Scene scene, string id)
        {
            return WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                       .FirstOrDefault(x => x.StableInstanceId == id) ??
                   throw new InvalidOperationException("Production body is missing: " + id);
        }
        static void ClearTrialData()
        {
            SessionState.EraseString("PolarityBrawl.Workshop.TrialRequest");
            SessionState.EraseBool("Workshop.ManualStart");
            foreach (string fieldName in new[] { "results", "previousResults" })
            {
                var field = typeof(WorkshopTrials).GetField(fieldName,
                    BindingFlags.NonPublic | BindingFlags.Static);
                if (field?.GetValue(null) is System.Collections.IList list) list.Clear();
            }
            foreach (string file in new[] { "latest-trials.json", "previous-trials.json" })
            {
                string path = Path.Combine(WorkshopPaths.EvidenceRoot, file);
                if (File.Exists(path)) File.Delete(path);
            }
            EditorApplication.isPaused = false;
            Time.timeScale = 1f;
            Time.captureDeltaTime = 0f;
        }

        static void AssertNoFalsePass(IEnumerable<WorkshopTrialResult> results, string label)
        {
            foreach (var result in results)
                if (WorkshopTrials.EffectiveStatus(result) == "PASS")
                    Require(WorkshopTrials.IsTruthfulPass(result),
                        label + " contained a false PASS for " + result.bodyId);
        }

        static bool ButtonAvailable(string name)
        {
            if (!EditorApplication.isPlaying) return false;
            var scene = SceneManager.GetActiveScene();
            var button = Resources.FindObjectsOfTypeAll<Button>()
                .FirstOrDefault(x => x != null && x.gameObject.scene == scene && x.name == name);
            return button != null && button.gameObject.activeInHierarchy && button.interactable;
        }

        static void Click(string name) => MapEditorAdminM5EvidenceRunner.ClickButton(name);

        static void Input(string name, string value) =>
            MapEditorAdminM5EvidenceRunner.CommitInput(name, value);
        static string Pack(IEnumerable<WorkshopTrialResult> results)
        {
            return JsonUtility.ToJson(new M5CompletionResultPack
            {
                results = results.Select(Clone).ToList()
            });
        }

        static WorkshopTrialResult Clone(WorkshopTrialResult value) =>
            JsonUtility.FromJson<WorkshopTrialResult>(JsonUtility.ToJson(value));

        static void SetPhase(string phase)
        {
            state.phase = phase;
            state.phaseStartedUtcTicks = DateTime.UtcNow.Ticks;
            SaveState();
            Debug.Log("M5_COMPLETION_PHASE " + phase);
        }

        static string EvidenceRoot()
        {
            string root = Environment.GetEnvironmentVariable(EvidenceEnvironment);
            if (string.IsNullOrWhiteSpace(root))
                throw new InvalidOperationException(EvidenceEnvironment + " is required.");
            return root;
        }

        static string StatePath() => Path.Combine(EvidenceRoot(), "runtime", "runner-state.json");

        static M5CompletionState LoadState()
        {
            string path = StatePath();
            return File.Exists(path)
                ? JsonUtility.FromJson<M5CompletionState>(File.ReadAllText(path))
                : null;
        }

        static void SaveState()
        {
            string path = StatePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonUtility.ToJson(state, true));
        }
        static void Complete()
        {
            ValidateFinalState();
            state.success = true;
            state.finishedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            state.phase = "COMPLETE";
            state.phaseStartedUtcTicks = DateTime.UtcNow.Ticks;
            SaveState();
            string report = Path.Combine(EvidenceRoot(), "runtime", "m5-completion-report.json");
            File.WriteAllText(report, JsonUtility.ToJson(state, true));
            Debug.Log("M5_COMPLETION_PASS " + report);
            EditorApplication.Exit(0);
        }

        static void ValidateFinalState()
        {
            Require(state.schema == 4, "Acceptance report schema is not current.");
            Require(!string.IsNullOrWhiteSpace(state.candidateCommit) &&
                    !string.IsNullOrWhiteSpace(state.baseCommit),
                "Acceptance report is not bound to candidate/base commits.");
            Require(state.oldSawRunning && state.visualSawRunning && state.replaySawRunning,
                "Legacy/Visual/replay production simulations were not all observed running.");
            Require(state.controlSawRunning && state.pauseVerified && state.stepVerified &&
                    state.resetVerified && state.cancelVerified,
                "Pause/Step/Reset/Cancel production controls were not all verified.");
            Require(state.returnVisible && state.parityInput && state.parityOutcome &&
                    state.replayInput && state.replayOutcome && state.movingPose,
                "Return, parity, replay or MOVING POSE acceptance is incomplete.");
            Require(state.parityIncludesHouseAndCharacter && state.characterBoneCount > 0 &&
                    !string.IsNullOrEmpty(state.characterId) &&
                    state.selectedIds.Contains(state.houseId) && state.selectedIds.Contains(state.characterId),
                "M5-H parity did not include both the house and a real skeletal character.");
            Require(state.saveStatus == "SAVED" && state.staleVerified,
                "Real Save and old-result STALE transition are incomplete.");
            Require(state.postSaveSawRunning && state.postSaveResultCount > 0 &&
                    state.postSaveReplaySawRunning && state.postSaveReplayInput &&
                    state.postSaveReplayOutcome && state.fullHouseCycleVerified,
                "Post-Save house trial/result/replay cycle is incomplete.");
        }

        static void Fail(Exception error)
        {
            try
            {
                state ??= new M5CompletionState { outputRoot = EvidenceRoot() };
                state.failure = error.ToString();
                state.success = false;
                state.finishedUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                state.phase = "FAILED";
                state.phaseStartedUtcTicks = DateTime.UtcNow.Ticks;
                SaveState();
                string report = Path.Combine(EvidenceRoot(), "runtime", "m5-completion-report.json");
                File.WriteAllText(report, JsonUtility.ToJson(state, true));
            }
            catch (Exception writeError)
            {
                Debug.LogException(writeError);
            }
            Debug.LogException(error);
            EditorApplication.Exit(2);
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
