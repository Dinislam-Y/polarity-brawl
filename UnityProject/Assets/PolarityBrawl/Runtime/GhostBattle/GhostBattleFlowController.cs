using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using PolarityBrawl.Core;
using PolarityBrawl.Core.GhostBattle;
using PolarityBrawl.Core.Match;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime.GhostBattle
{
    public enum GhostBattleMode
    {
        ModeSelection = 0,
        Solo = 1,
        GhostBattle = 2
    }

    internal enum GhostActorPhase
    {
        Dormant = 0,
        SpawnProtected = 1,
        Roaming = 2,
        PursuingPlayer = 3,
        PursuingGhost = 4,
        Recovering = 5,
        Respawning = 6
    }

    [DefaultExecutionOrder(1000)]
    [DisallowMultipleComponent]
    public sealed partial class GhostBattleFlowController : MonoBehaviour
    {
        public const string LocalBestScoreKey = "pb.best-score-half-units.v1";
        public const float ProductionMatchDurationSeconds = 90f;
        public const int ProductionOpponentCount = 3;
        public const int ProductionSamplesPerSecond = 10;
        public const float ProductionFirstOpponentActivationSeconds = 12f;
        public const float ProductionSecondOpponentActivationSeconds = 30f;
        public const float ProductionThirdOpponentActivationSeconds = 48f;
        public const float ProductionPlayerAggroEdgeRangeMetres = 4f;
        public const float ProductionPlayerAggroDwellSeconds = 0.35f;
        public const float ProductionPlayerPursuitSeconds = 2.25f;
        public const float ProductionPlayerPursuitSpeedMultiplier = 1.30f;
        public const float ProductionPlayerPursuitCooldownSeconds = 8f;
        public const float ProductionPlayerEscapeEdgeDistanceMetres = 8f;
        public const float ProductionReplayLeashMetres = 9f;
        public const float ProductionReplayReturnSeconds = 1.5f;
        public const float ProductionLethalWarningSeconds = 1f;
        public const float ProductionBotAggroEdgeRangeMetres = 5f;
        public const float ProductionBotDiameterAdvantageMetres = 0.10f;
        public const float ProductionBotPursuitSeconds = 1.5f;
        public const float ProductionBotPursuitSpeedMultiplier = 1.15f;
        public const float ProductionBotContactCommitSeconds = 0.5f;
        public const float ProductionBotReplayLeashMetres = 6f;
        public const float ProductionBotTargetCooldownSeconds = 10f;
        public const float ProductionBotPacifiedSeconds = 6f;
        public const int ProductionBotPursuitsPerLife = 2;
        public const float ProductionRespawnDelaySeconds = 4f;
        public const float ProductionRespawnProtectionSeconds = 3f;
        public const float ProductionPostProtectionPacifiedSeconds = 1f;
        public const int ProductionBotDefeatBonusHalfUnits = 4;
        public const int ProductionBotBonusCapHalfUnits = 12;
        public const float ProductionStandingsRefreshSeconds = 0.2f;
        public const float ProductionTurboExhaustionGraceSeconds = 1f;

        private const int CommitEnvelopeOverheadBytes = 48;
        private const int ReservedPushBytes = 1024;
        private const float NavigationPressThreshold = 0.5f;
        private const float NavigationReleaseThreshold = 0.2f;

        [Header("Runtime")]
        [SerializeField] private PolarityArenaSession session;
        [SerializeField] private GameplayHudPresenter hud;
        [SerializeField] private GhostSessionBridge bridge;
        [SerializeField] private Transform ghostActorContainer;

        [Header("Match")]
        [SerializeField, Min(10f)] private float matchDurationSeconds = ProductionMatchDurationSeconds;
        [SerializeField, Range(1, GhostSessionBridge.MaximumOpponentCount)]
        private int opponentCount = ProductionOpponentCount;
        [SerializeField, Range(1, 30)] private int samplesPerSecond = ProductionSamplesPerSecond;
        [SerializeField, Range(0f, 1f)] private float requiredDiameterAdvantage = 0.05f;
        [SerializeField, Min(1)] private int ghostDefeatRewardHalfUnits = 10;

        [Header("Reactive ghost AI")]
        [SerializeField] private float[] opponentActivationSeconds =
        {
            ProductionFirstOpponentActivationSeconds,
            ProductionSecondOpponentActivationSeconds,
            ProductionThirdOpponentActivationSeconds
        };
        [SerializeField, Min(0.1f)] private float playerAggroEdgeRangeMetres =
            ProductionPlayerAggroEdgeRangeMetres;
        [SerializeField, Min(0f)] private float playerAggroDwellSeconds =
            ProductionPlayerAggroDwellSeconds;
        [SerializeField, Min(0.1f)] private float playerPursuitSeconds =
            ProductionPlayerPursuitSeconds;
        [SerializeField, Min(1f)] private float playerPursuitSpeedMultiplier =
            ProductionPlayerPursuitSpeedMultiplier;
        [SerializeField, Min(0f)] private float playerPursuitCooldownSeconds =
            ProductionPlayerPursuitCooldownSeconds;
        [SerializeField, Min(0.1f)] private float playerEscapeEdgeDistanceMetres =
            ProductionPlayerEscapeEdgeDistanceMetres;
        [SerializeField, Min(0.1f)] private float replayLeashMetres = ProductionReplayLeashMetres;
        [SerializeField, Min(0.1f)] private float replayReturnSeconds = ProductionReplayReturnSeconds;
        [SerializeField, Min(1f)] private float lethalWarningSeconds = ProductionLethalWarningSeconds;
        [SerializeField, Min(0.1f)] private float botAggroEdgeRangeMetres =
            ProductionBotAggroEdgeRangeMetres;
        [SerializeField, Min(0f)] private float botDiameterAdvantageMetres =
            ProductionBotDiameterAdvantageMetres;
        [SerializeField, Min(0.1f)] private float botPursuitSeconds = ProductionBotPursuitSeconds;
        [SerializeField, Min(1f)] private float botPursuitSpeedMultiplier =
            ProductionBotPursuitSpeedMultiplier;
        [SerializeField, Min(0.1f)] private float botContactCommitSeconds =
            ProductionBotContactCommitSeconds;
        [SerializeField, Min(0.1f)] private float botReplayLeashMetres =
            ProductionBotReplayLeashMetres;
        [SerializeField, Min(0f)] private float botTargetCooldownSeconds =
            ProductionBotTargetCooldownSeconds;
        [SerializeField, Min(0f)] private float botPacifiedSeconds = ProductionBotPacifiedSeconds;
        [SerializeField, Min(1)] private int botPursuitsPerLife = ProductionBotPursuitsPerLife;
        [SerializeField, Min(0.1f)] private float respawnDelaySeconds = ProductionRespawnDelaySeconds;
        [SerializeField, Min(0f)] private float respawnProtectionSeconds =
            ProductionRespawnProtectionSeconds;
        [SerializeField, Min(0f)] private float postProtectionPacifiedSeconds =
            ProductionPostProtectionPacifiedSeconds;
        [SerializeField, Min(1)] private int botDefeatBonusHalfUnits =
            ProductionBotDefeatBonusHalfUnits;
        [SerializeField, Min(1)] private int botBonusCapHalfUnits = ProductionBotBonusCapHalfUnits;

        [SerializeField, Range(64 * 1024, GhostSessionBridge.MaximumRecordedSessionBytes)]
        private int recordingBudgetBytes = 180 * 1024;
        [SerializeField, Range(0, 120000)] private int maximumOpponentTurnTimeMs = 250;
        [SerializeField] private int mockSeed = 173;

        [Header("Ghost presentation")]
        [SerializeField] private Color[] ghostColors =
        {
            new Color(0.28f, 0.88f, 1f, 1f),
            new Color(1f, 0.52f, 0.72f, 1f),
            new Color(0.73f, 0.96f, 0.40f, 1f)
        };
        [SerializeField] private Color turboColor = new Color(1f, 0.84f, 0.25f, 1f);

        [Header("Responsive UI")]
        [SerializeField, Range(0.5f, 1f)] private float tabletPortraitScale = 0.72f;

        [Header("Match UI")]
        [SerializeField] private GameObject timerPanel;
        [SerializeField] private Text timerText;
        [SerializeField] private Text liveStatusText;

        [Header("Result UI")]
        [SerializeField] private GameObject ghostResultPanel;
        [SerializeField] private Text resultTitleText;
        [SerializeField] private Text resultSummaryText;
        [SerializeField] private Text bestScoreText;
        [SerializeField] private Button playAgainButton;
        [SerializeField] private Button homeButton;

        private readonly List<GhostReplayActor> actors = new List<GhostReplayActor>(ProductionOpponentCount);
        private readonly List<Task<GhostSessionOperationResult>> pendingCommits =
            new List<Task<GhostSessionOperationResult>>(1024);
        private readonly List<int> opponentScoreScratch = new List<int>(ProductionOpponentCount);
        private readonly List<StandingEntry> standingsScratch = new List<StandingEntry>(ProductionOpponentCount + 1);
        private readonly StringBuilder standingsBuilder = new StringBuilder(96);

        private GhostRecordingSampler localSampler;
        private GhostBattleMode mode = GhostBattleMode.ModeSelection;
        private GhostMatchOutcome lastOutcome = GhostMatchOutcome.Defeat;
        private MatchRun matchRun;
        private bool matchClockFrozenForValidation;
        private IMatchCompletionTargetProvider completionTargetProvider;
        private readonly List<MatchDomainEvent> matchEventScratch = new List<MatchDomainEvent>(16);
        private readonly List<MatchDomainEvent> pendingProjections = new List<MatchDomainEvent>(8);
        private long projectedEventSequence;
        private float matchElapsedSeconds => matchRun != null ? matchRun.ElapsedSeconds : 0f;
        private int committedSampleCount;
        private int flowGeneration;
        private int localBestScoreHalfUnits;
        private int transactionEventCount;
        private int finishEventCount;
        private bool loading;
        private bool matchRunning;
        private bool finishing;
        private bool initUsedFallback;
        private string lastBridgeMessage = string.Empty;
        private RectTransform resultCard;
        private RectTransform timerCard;
        private ApprovedGhostResultPresentation approvedResultPresentation;
        private Text playAgainButtonText;
        private Text homeButtonText;
        private Vector2Int lastUiScreenSize;
        private Selectable navigationDefault;
        private bool navigationInputArmed;
        private int lastTopOpponentScore;
        private bool resultSaving;
        private float noPlayerAggroUntil;
        private float nextBotHuntAllowedAt;
        private float nextStandingsRefreshAt;
        private string liveStandingsText = string.Empty;
        private int renderedRemainingSeconds = int.MinValue;
        private int renderedStatusScoreHalfUnits = int.MinValue;
        private int renderedActiveGhostCount = int.MinValue;
        private int renderedStandingsSignature = int.MinValue;
        private bool turboWasExhausted;

        public readonly struct HudStanding
        {
            public HudStanding(string id, string name, int score, int order, bool entered, float waiting)
            { Id = id; Name = name; ScoreHalfUnits = score; Order = order; HasEntered = entered; WaitingSeconds = waiting; }
            public string Id { get; }
            public string Name { get; }
            public int ScoreHalfUnits { get; }
            public int Order { get; }
            public bool HasEntered { get; }
            public float WaitingSeconds { get; }
            public bool IsLocal => Order < 0;
        }

        public readonly struct HudDefeat
        {
            public HudDefeat(string winner, string defeated, float time)
            { Winner = winner; Defeated = defeated; Time = time; }
            public string Winner { get; }
            public string Defeated { get; }
            public float Time { get; }
        }

        public const string HudLocalPlayerId = "local-player";
        private readonly Dictionary<string, string> hudOpponentNames = new Dictionary<string, string>();
        private readonly List<HudDefeat> hudDefeats = new List<HudDefeat>(2);
        public int LocalDefeatCount { get; private set; }
        public IReadOnlyList<HudDefeat> RecentHudDefeats => hudDefeats;

        public string HudPlayerName(string id)
        {
            if (id == HudLocalPlayerId) return hud != null && hud.UiLocalization != null &&
                hud.UiLocalization.ActiveLocale == "ru" ? "ИГРОК" : "PLAYER";
            return hudOpponentNames.TryGetValue(id, out var name) ? name : "BOT";
        }

        public void CopyHudStandings(List<HudStanding> destination)
        {
            destination.Clear();
            if (session == null) return;
            destination.Add(new HudStanding(HudLocalPlayerId, HudPlayerName(HudLocalPlayerId),
                session.ScoreHalfUnits, -1, true, 0));
            foreach (var actor in actors)
                destination.Add(new HudStanding(actor.Id, HudPlayerName(actor.Id), actor.ScoreHalfUnits,
                    actor.DisplayNumber, actor.Phase != GhostActorPhase.Dormant,
                    Mathf.Max(0, actor.ActivationSeconds - matchElapsedSeconds)));
            destination.Sort((a, b) =>
            {
                var entered = b.HasEntered.CompareTo(a.HasEntered);
                if (entered != 0) return entered;
                var score = b.ScoreHalfUnits.CompareTo(a.ScoreHalfUnits);
                return score != 0 ? score : a.Order.CompareTo(b.Order);
            });
        }

        private void RecordHudDefeat(string winner, string defeated)
        {
            if (winner == HudLocalPlayerId) LocalDefeatCount++;
            if (hudDefeats.Count == 2) hudDefeats.RemoveAt(0);
            hudDefeats.Add(new HudDefeat(winner, defeated, matchElapsedSeconds));
        }

        public GhostBattleMode Mode => mode;
        public GhostMatchOutcome LastOutcome => lastOutcome;
        public float MatchDurationSeconds => matchDurationSeconds;
        public float MatchElapsedSeconds => matchElapsedSeconds;
        public float RemainingSeconds => matchRun != null ? matchRun.RemainingSeconds : 0f;
        public bool MatchTimerVisible => matchRunning && mode != GhostBattleMode.ModeSelection;
        public MatchRunSnapshot MatchSnapshot => matchRun != null ? matchRun.Snapshot : default;
        public int ActiveGhostCount
        {
            get
            {
                var count = 0;
                for (var index = 0; index < actors.Count; index++)
                    if (actors[index].IsActive) count++;
                return count;
            }
        }
        public int LoadedGhostCount => actors.Count;
        public int LocalBestScoreHalfUnits => localBestScoreHalfUnits;
        public bool HasLoadedLocalBestScore { get; private set; }
        public event Action MatchVictoryCommitted;
        public int TransactionEventCount => transactionEventCount;
        public int FinishEventCount => finishEventCount;
        public bool MatchRunning => matchRunning;
        public bool IsPreparing => loading;
        public int FlowGeneration => flowGeneration;
        public bool InitUsedFallback => initUsedFallback;
        public int PursuingGhostCount => CountActorsInPhase(GhostActorPhase.PursuingPlayer) +
                                          CountActorsInPhase(GhostActorPhase.PursuingGhost);
        public int RespawningGhostCount => CountActorsInPhase(GhostActorPhase.Respawning);
        public string LiveStandingsText => liveStandingsText;
        public IReadOnlyList<float> OpponentActivationSeconds => opponentActivationSeconds;
        public float PlayerAggroEdgeRangeMetres => playerAggroEdgeRangeMetres;
        public float PlayerPursuitSeconds => playerPursuitSeconds;
        public float PlayerPursuitSpeedMultiplier => playerPursuitSpeedMultiplier;
        public float ReplayLeashMetres => replayLeashMetres;
        public float RespawnDelaySeconds => respawnDelaySeconds;
        public float RespawnProtectionSeconds => respawnProtectionSeconds;
        public bool HasProductionReactiveConfiguration =>
            opponentActivationSeconds != null &&
            opponentActivationSeconds.Length >= ProductionOpponentCount &&
            Mathf.Approximately(opponentActivationSeconds[0], ProductionFirstOpponentActivationSeconds) &&
            Mathf.Approximately(opponentActivationSeconds[1], ProductionSecondOpponentActivationSeconds) &&
            Mathf.Approximately(opponentActivationSeconds[2], ProductionThirdOpponentActivationSeconds) &&
            Mathf.Approximately(playerAggroEdgeRangeMetres, ProductionPlayerAggroEdgeRangeMetres) &&
            Mathf.Approximately(playerAggroDwellSeconds, ProductionPlayerAggroDwellSeconds) &&
            Mathf.Approximately(playerPursuitSeconds, ProductionPlayerPursuitSeconds) &&
            Mathf.Approximately(playerPursuitSpeedMultiplier, ProductionPlayerPursuitSpeedMultiplier) &&
            Mathf.Approximately(playerPursuitCooldownSeconds, ProductionPlayerPursuitCooldownSeconds) &&
            Mathf.Approximately(playerEscapeEdgeDistanceMetres, ProductionPlayerEscapeEdgeDistanceMetres) &&
            Mathf.Approximately(replayLeashMetres, ProductionReplayLeashMetres) &&
            Mathf.Approximately(replayReturnSeconds, ProductionReplayReturnSeconds) &&
            Mathf.Approximately(lethalWarningSeconds, ProductionLethalWarningSeconds) &&
            Mathf.Approximately(botAggroEdgeRangeMetres, ProductionBotAggroEdgeRangeMetres) &&
            Mathf.Approximately(botDiameterAdvantageMetres, ProductionBotDiameterAdvantageMetres) &&
            Mathf.Approximately(botPursuitSeconds, ProductionBotPursuitSeconds) &&
            Mathf.Approximately(botPursuitSpeedMultiplier, ProductionBotPursuitSpeedMultiplier) &&
            Mathf.Approximately(botContactCommitSeconds, ProductionBotContactCommitSeconds) &&
            Mathf.Approximately(botReplayLeashMetres, ProductionBotReplayLeashMetres) &&
            Mathf.Approximately(botTargetCooldownSeconds, ProductionBotTargetCooldownSeconds) &&
            Mathf.Approximately(botPacifiedSeconds, ProductionBotPacifiedSeconds) &&
            botPursuitsPerLife == ProductionBotPursuitsPerLife &&
            Mathf.Approximately(respawnDelaySeconds, ProductionRespawnDelaySeconds) &&
            Mathf.Approximately(respawnProtectionSeconds, ProductionRespawnProtectionSeconds) &&
            Mathf.Approximately(postProtectionPacifiedSeconds,
                ProductionPostProtectionPacifiedSeconds) &&
            botDefeatBonusHalfUnits == ProductionBotDefeatBonusHalfUnits &&
            botBonusCapHalfUnits == ProductionBotBonusCapHalfUnits;
        public GameObject TimerPanel => timerPanel;
        public GameObject GhostResultPanel => ghostResultPanel;

        private void Awake()
        {
            ValidateOrThrow();
            CacheResponsiveUi();
            CacheLocalizedUi();
            ConfigureNavigation();
            ApplyResponsiveUi(true);
            try
            {
                localBestScoreHalfUnits = Mathf.Max(0, PlayerProfileService.Profile.bestScoreHalfUnits);
                HasLoadedLocalBestScore = PlayerProfileService.StorageAvailable;
            }
            catch (Exception exception)
            {
                HasLoadedLocalBestScore = false;
                Debug.LogWarning("PB local best score unavailable: " + exception.Message);
            }
            BindListeners();
            RefreshLocalizedUi();

            timerPanel.SetActive(false);
            ghostResultPanel.SetActive(false);

            // Existing deterministic PlayMode and acceptance checks load the production scene directly.
            // They retain the original always-playing Solo behavior; the release UI is exercised in players.
            if (Application.isBatchMode || FrontendFlowController.HasActiveInstance) return;
            Debug.LogError("PB playable scene requires FrontendFlowController.", this);
        }

        private void OnDestroy()
        {
            AbandonActiveRun();
            UnbindListeners();
            ClearAsyncArena();
            ClearGhostActors();
            PlayerPrefs.Save();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) PlayerPrefs.Save();
        }

        private float nextPublicationSync;

        private void Update()
        {
            if (Time.unscaledTime >= nextPublicationSync)
            {
                nextPublicationSync = Time.unscaledTime + 5f;
                // The profile service already merged the provider snapshot; pull the result.
                SaveBestScore(PlayerProfileService.Profile.bestScoreHalfUnits);
            }
            ApplyResponsiveUi(false);
            UpdateMatchUiVisibility();
            if ((mode != GhostBattleMode.GhostBattle && mode != GhostBattleMode.Solo) ||
                !matchRunning || finishing || matchRun == null)
                return;
            if (!session.GameplaySimulationActive) return;

            var deltaTime = Mathf.Max(0f, Time.unscaledDeltaTime);
            if (mode == GhostBattleMode.GhostBattle)
            {
                CaptureLocalState();
                if (asyncArenaActive)
                    TickAsyncArena(deltaTime);
                else
                {
                    UpdateGhostActors(deltaTime);
                    ResolveContacts();
                }
            }
            if (!matchClockFrozenForValidation)
            {
                matchRun.ReportScore(session.ScoreHalfUnits);
                matchRun.Tick(deltaTime);
            }
            DrainMatchEvents();
            if (mode == GhostBattleMode.GhostBattle) UpdateMatchUi();
        }

        private void LateUpdate()
        {
            if (EventSystem.current == null || EventSystem.current.currentSelectedGameObject != null ||
                navigationDefault == null ||
                !ghostResultPanel.activeInHierarchy)
                return;

            var navigationMagnitude = ReadNavigationMagnitude();
            if (!navigationInputArmed)
            {
                navigationInputArmed = navigationMagnitude <= NavigationReleaseThreshold;
                return;
            }
            if (navigationMagnitude < NavigationPressThreshold || !navigationDefault.IsActive() ||
                !navigationDefault.IsInteractable())
                return;
            EventSystem.current.SetSelectedGameObject(navigationDefault.gameObject);
            navigationInputArmed = false;
        }

        public void Configure(
            PolarityArenaSession targetSession,
            GameplayHudPresenter targetHud,
            GhostSessionBridge targetBridge,
            Transform actorContainer,
            GameObject matchTimerPanel,
            Text matchTimerText,
            Text matchStatusText,
            GameObject resultPanel,
            Text resultTitle,
            Text resultSummary,
            Text localBest,
            Button playAgain,
            Button returnHome)
        {
            session = targetSession;
            hud = targetHud;
            bridge = targetBridge;
            ghostActorContainer = actorContainer;
            timerPanel = matchTimerPanel;
            timerText = matchTimerText;
            liveStatusText = matchStatusText;
            ghostResultPanel = resultPanel;
            resultTitleText = resultTitle;
            resultSummaryText = resultSummary;
            bestScoreText = localBest;
            playAgainButton = playAgain;
            homeButton = returnHome;
        }

        public void ValidateOrThrow()
        {
            if (session == null || hud == null || bridge == null || ghostActorContainer == null)
                throw new InvalidOperationException("Ghost Battle runtime references are incomplete.");
            if (session.ApertureVisualRoot == null)
                throw new InvalidOperationException("Ghost Battle requires the saved aperture visual source.");
            if (timerPanel == null || timerText == null || liveStatusText == null ||
                ghostResultPanel == null || resultTitleText == null || resultSummaryText == null ||
                bestScoreText == null || playAgainButton == null || homeButton == null)
                throw new InvalidOperationException("Ghost Battle UI references are incomplete.");
            if (matchDurationSeconds < 10f || opponentCount < 1 || samplesPerSecond < 1 ||
                requiredDiameterAdvantage < 0f || ghostDefeatRewardHalfUnits < 1)
                throw new InvalidOperationException("Ghost Battle serialized match settings are invalid.");
            if (opponentActivationSeconds == null || opponentActivationSeconds.Length < opponentCount ||
                playerAggroEdgeRangeMetres <= 0f || playerAggroDwellSeconds < 0f ||
                playerPursuitSeconds <= 0f || playerPursuitSpeedMultiplier < 1f ||
                playerPursuitCooldownSeconds < 0f || playerEscapeEdgeDistanceMetres <= 0f ||
                replayLeashMetres <= 0f || replayReturnSeconds <= 0f || lethalWarningSeconds < 1f ||
                botAggroEdgeRangeMetres <= 0f || botDiameterAdvantageMetres < 0f ||
                botPursuitSeconds <= 0f || botPursuitSpeedMultiplier < 1f ||
                botContactCommitSeconds <= 0f || botContactCommitSeconds >= botPursuitSeconds ||
                botReplayLeashMetres <= 0f || botTargetCooldownSeconds < 0f ||
                botPacifiedSeconds < 0f || botPursuitsPerLife < 1 || respawnDelaySeconds <= 0f ||
                respawnProtectionSeconds < 0f || postProtectionPacifiedSeconds < 0f ||
                botDefeatBonusHalfUnits < 1 || botBonusCapHalfUnits < botDefeatBonusHalfUnits)
                throw new InvalidOperationException("Ghost Battle reactive AI settings are invalid.");
            var previousActivation = -1f;
            for (var index = 0; index < opponentCount; index++)
            {
                var activation = opponentActivationSeconds[index];
                if (!float.IsFinite(activation) || activation < 0f || activation >= matchDurationSeconds ||
                    activation <= previousActivation)
                    throw new InvalidOperationException(
                        "Ghost Battle opponent activation times must be finite, ordered, and inside the match.");
                previousActivation = activation;
            }
            if (recordingBudgetBytes < 64 * 1024 ||
                recordingBudgetBytes > GhostSessionBridge.MaximumRecordedSessionBytes)
                throw new InvalidOperationException("Ghost Battle recording budget must stay within 64-200 KB.");
            if (ghostColors == null || ghostColors.Length == 0)
                throw new InvalidOperationException("Ghost Battle requires at least one ghost presentation color.");
            if (tabletPortraitScale < 0.5f || tabletPortraitScale > 1f)
                throw new InvalidOperationException("Ghost Battle tablet UI scale is outside its safe range.");
            if (ghostResultPanel.transform.Find("ResultCard") == null)
                throw new InvalidOperationException("Ghost Battle responsive card hierarchy is incomplete.");
            if (timerPanel.GetComponentInParent<SafeAreaFitter>() == null)
                throw new InvalidOperationException("Ghost Battle status must be anchored under a safe-area root.");
            foreach (var button in new[] { playAgainButton, homeButton })
            {
                var feedback = button.GetComponent<FriendlyPauseSelectableFeedback>();
                var image = button.targetGraphic as Image;
                if (feedback == null || !feedback.HasSelectionFeedback)
                    throw new InvalidOperationException(button.name + " requires ring-free interaction feedback.");
                if (image == null || image.sprite == null || image.type != Image.Type.Sliced)
                    throw new InvalidOperationException(button.name + " requires a saved rounded sliced body.");
            }
            if (bridge.gameObject.name.IndexOf('|') >= 0)
                throw new InvalidOperationException("Ghost bridge receiver names cannot contain a separator.");
        }

        public void ReturnHomeFromResult()
        {
            if (FrontendFlowController.TryReturnHomeFromGhostResult()) return;
            Debug.LogError("PB Ghost result cannot return Home because no frontend route owner is active.", this);
        }

        public void CancelForFrontendNavigation()
        {
            session?.ActiveSourceCampaign?.CancelRun();
            AbandonActiveRun();
            flowGeneration++;
            loading = false;
            matchRunning = false;
            finishing = false;
            resultSaving = false;
            mode = GhostBattleMode.ModeSelection;
            pendingCommits.Clear();
            ClearAsyncArena();
            ClearGhostActors();
            if (session != null)
            {
                if (session.enabled && session.PresentationState == ArenaPresentationState.Playing)
                    session.Pause();
                session.enabled = false;
            }
            if (timerPanel != null) timerPanel.SetActive(false);
            if (ghostResultPanel != null) ghostResultPanel.SetActive(false);
            if (hud != null)
            {
                hud.SetMatchContext(false, string.Empty, string.Empty);
                hud.SetGameplayHudSuppressed(true);
                hud.MobileControls?.SetGameplayActive(false);
                hud.MobileControls?.ResetInput();
            }
        }

        public void StartSolo()
        {
            if (loading) return;
            AbandonActiveRun();
            flowGeneration++;
            matchRunning = false;
            finishing = false;
            resultSaving = false;
            mode = GhostBattleMode.Solo;
            pendingCommits.Clear();
            ClearAsyncArena();
            ClearGhostActors();
            timerPanel.SetActive(false);
            ghostResultPanel.SetActive(false);
            hud.SetMatchContext(false, string.Empty, string.Empty);
            hud.SetGameplayHudSuppressed(false);
            session.enabled = true;
            var sourceCampaign = session.ActiveSourceCampaign;
            if (sourceCampaign != null)
            {
                sourceCampaign.BeginRun();
                return;
            }
            session.RestartSession();
            if (!TryResolveCompletionTarget(out var targetHalfUnits))
            {
                session.enabled = false;
                return;
            }
            matchClockFrozenForValidation = false;
            matchRun = new MatchRun(MatchRules.ForSolo(targetHalfUnits), new MatchRunId(flowGeneration));
            matchRun.TryStart();
            matchRunning = true;
            // Consume only after the run exists and is running; a failed preparation keeps the grant.
            session.TryApplyRewardedSoloStart("solo-run-" + matchRun.RunId.Value);
            DrainMatchEvents();
        }

        public void StartGhostBattle() => StartAsyncArena();

        private void BindListeners()
        {
            playAgainButton.onClick.AddListener(ReplayGhostBattle);
            homeButton.onClick.AddListener(ReturnHomeFromResult);
            bridge.TransactionReceived += OnTransactionReceived;
            bridge.OpponentFinished += OnOpponentFinished;
            bridge.Error += OnBridgeError;
            session.SnapshotChanged += OnSnapshotChanged;
            session.SessionRestarted += OnSessionRestarted;
            session.PresentationStateChanged += OnPresentationStateChanged;
            if (hud.UiLocalization != null) hud.UiLocalization.LocaleChanged += RefreshLocalizedUi;
        }

        private void ReplayGhostBattle()
        {
            if (FrontendFlowController.TryReplayGhostBattleFromResult()) return;
            StartGhostBattle();
        }

        private void ConfigureNavigation()
        {
            ConfigurePair(playAgainButton, homeButton);
            ConfigurePair(homeButton, playAgainButton);
        }

        private static void ConfigurePair(Selectable selectable, Selectable other)
        {
            if (selectable == null || other == null) return;
            var navigation = selectable.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = other;
            navigation.selectOnDown = other;
            navigation.selectOnLeft = other;
            navigation.selectOnRight = other;
            selectable.navigation = navigation;
        }

        private void UnbindListeners()
        {
            if (playAgainButton != null)
            {
                playAgainButton.onClick.RemoveListener(StartGhostBattle);
                playAgainButton.onClick.RemoveListener(ReplayGhostBattle);
            }
            if (homeButton != null) homeButton.onClick.RemoveListener(ReturnHomeFromResult);
            if (bridge != null)
            {
                bridge.TransactionReceived -= OnTransactionReceived;
                bridge.OpponentFinished -= OnOpponentFinished;
                bridge.Error -= OnBridgeError;
            }
            if (session != null)
            {
                session.SnapshotChanged -= OnSnapshotChanged;
                session.SessionRestarted -= OnSessionRestarted;
                session.PresentationStateChanged -= OnPresentationStateChanged;
            }
            if (hud != null && hud.UiLocalization != null)
                hud.UiLocalization.LocaleChanged -= RefreshLocalizedUi;
        }

        private void OnSnapshotChanged(GameplaySnapshot snapshot)
        {
            SaveBestScore(snapshot.scoreHalfUnits);
        }

        private void SaveBestScore(int scoreHalfUnits)
        {
            if (scoreHalfUnits <= localBestScoreHalfUnits) return;
            localBestScoreHalfUnits = scoreHalfUnits;
            HasLoadedLocalBestScore = true;
            PlayerProfileService.RecordBestScore(localBestScoreHalfUnits);
        }

        private void OnTransactionReceived(GhostSessionTransactionBatch batch)
        {
            if (batch != null) transactionEventCount += batch.Transactions.Length;
        }

        private void OnSessionRestarted()
        {
            // A raw world-reset retires the live run identity without re-entering the mode: every
            // product retry path (HUD buttons, pause menu, result Play Again) re-enters through the
            // mode-owned start, while fixture/test resets must not trigger a second world reset.
            if (!matchRunning || finishing || matchRun == null) return;
            AbandonActiveRun();
            matchRunning = false;
        }

        private void OnPresentationStateChanged(ArenaPresentationState state)
        {
            if (matchRun == null || !matchRunning) return;
            if (state == ArenaPresentationState.Paused) matchRun.Pause();
            else if (state == ArenaPresentationState.Playing) matchRun.Resume();
        }

        private void AbandonActiveRun()
        {
            pendingProjections.Clear();
            projectedEventSequence = 0;
            if (matchRun == null) return;
            matchRun.Abandon();
            matchRun = null;
        }

#if UNITY_EDITOR
        /// <summary>Editor-only seam: tests inject a deterministic completion target provider.</summary>
        internal IMatchCompletionTargetProvider CompletionTargetProviderForTests
        {
            set => completionTargetProvider = value;
        }
#endif

        private bool TryResolveCompletionTarget(out int targetHalfUnits)
        {
            if (completionTargetProvider == null)
                completionTargetProvider = new GrowthProfileCompletionTarget();
            if (completionTargetProvider.TryGetTarget(gameObject.scene.path, session.GrowthProfile,
                    out targetHalfUnits) && targetHalfUnits > 0)
                return true;
            targetHalfUnits = 0;
            Debug.LogError("PB match completion target unavailable; match run not started.", this);
            return false;
        }

        private void DrainMatchEvents()
        {
            if (matchRun == null) return;
            for (var i = 0; i < pendingProjections.Count; i++)
                ProjectDomainEvent(pendingProjections[i]);
            if (matchRun.PendingEventCount > 0)
            {
                matchRun.DrainEvents(matchEventScratch);
                for (var i = 0; i < matchEventScratch.Count; i++)
                    ProjectDomainEvent(matchEventScratch[i]);
                matchEventScratch.Clear();
            }
        }

        /// <summary>
        /// Exactly-once, retryable projection: a sequence already applied is skipped, a throwing
        /// projection stays queued in pendingProjections for the next step — the domain fact was
        /// already committed, only presentation retries.
        /// </summary>
        private void ProjectDomainEvent(in MatchDomainEvent domainEvent)
        {
            if (matchRun == null || domainEvent.RunId != matchRun.RunId) return;
            if (domainEvent.Sequence <= projectedEventSequence) return;
            try
            {
                DispatchDomainEvent(domainEvent);
                projectedEventSequence = domainEvent.Sequence;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                for (var i = 0; i < pendingProjections.Count; i++)
                    if (pendingProjections[i].Sequence == domainEvent.Sequence) return;
                pendingProjections.Add(domainEvent);
            }
        }

        private void DispatchDomainEvent(in MatchDomainEvent domainEvent)
        {
            if (matchRun == null || domainEvent.RunId != matchRun.RunId) return;
            switch (domainEvent.Kind)
            {
                case MatchDomainEventKind.RivalDefeatCommitted:
                {
                    var victim = arenaOpponents[domainEvent.VictimSlot - 1];
                    if (domainEvent.KillerSlot != 0)
                    {
                        var killer = arenaOpponents[domainEvent.KillerSlot - 1];
                        killer.Score = domainEvent.KillerScoreAfterHalfUnits;
                        killer.Kills = domainEvent.KillsAfter;
                        killer.Actor.SetArenaScore(killer.Score);
                    }
                    if (victim.Alive) RetireOpponent(victim);
                    var winner = domainEvent.KillerSlot == 0
                        ? LocalSnapshot()
                        : OpponentSnapshot(domainEvent.KillerSlot - 1);
                    var loser = OpponentSnapshot(domainEvent.VictimSlot - 1);
                    RecordArenaDefeat(domainEvent, winner, loser);
                    break;
                }
                case MatchDomainEventKind.LocalDefeated:
                {
                    var killer = arenaOpponents[domainEvent.KillerSlot - 1];
                    killer.Score = domainEvent.KillerScoreAfterHalfUnits;
                    killer.Kills = domainEvent.KillsAfter;
                    killer.Actor.SetArenaScore(killer.Score);
                    session.SetLocalPlayerDowned(true);
                    var winner = OpponentSnapshot(domainEvent.KillerSlot - 1);
                    var loser = LocalSnapshot();
                    RecordArenaDefeat(domainEvent, winner, loser);
                    break;
                }
                case MatchDomainEventKind.LocalRespawned:
                    session.RespawnLocalPlayer();
                    break;
                case MatchDomainEventKind.MatchOutcomeCommitted:
                    if (mode == GhostBattleMode.GhostBattle) FinishGhostMatch(true);
                    else EndSoloMatch(domainEvent.Outcome);
                    break;
            }
        }

        /// <summary>
        /// Ledger + feed projection, deduped by event sequence so a retry after a partial
        /// failure cannot add a second row.
        /// </summary>
        private void RecordArenaDefeat(in MatchDomainEvent domainEvent,
            ArenaParticipantSnapshot winner, ArenaParticipantSnapshot loser)
        {
            var recorded = false;
            for (var i = 0; i < arenaDefeats.Count; i++)
                if (arenaDefeats[i].EventId == domainEvent.Sequence) { recorded = true; break; }
            if (recorded) return;
            arenaDefeats.Add(new ArenaDefeatEvent(domainEvent.Sequence, winner, loser,
                domainEvent.MatchTimeSeconds, domainEvent.RewardHalfUnits));
            RecordHudDefeat(domainEvent.Kind == MatchDomainEventKind.LocalDefeated
                    ? domainEvent.KillerLifeId
                    : domainEvent.KillerSlot == 0 ? HudLocalPlayerId : winner.LifeId,
                domainEvent.Kind == MatchDomainEventKind.LocalDefeated ? HudLocalPlayerId : loser.LifeId);
            nextStandingsRefreshAt = 0f;
        }

        private void EndSoloMatch(MatchOutcome outcome)
        {
            matchRunning = false;
            SaveBestScore(session.ScoreHalfUnits);
            if (outcome == MatchOutcome.SoloVictory) MatchVictoryCommitted?.Invoke();
            session.EndExternalMatch(outcome == MatchOutcome.SoloFailure);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || UNITY_INCLUDE_TESTS
        /// <summary>Editor/dev-validation only: freezes the domain clock without touching arena motion.</summary>
        internal void SetMatchClockFrozenForValidation(bool frozen) => matchClockFrozenForValidation = frozen;

        /// <summary>Editor/dev-validation only: commits a local defeat through the real arena pipeline.</summary>
        internal bool DebugCommitLocalDefeatForValidation(int killerSlot)
        {
            if (matchRun == null || mode != GhostBattleMode.GhostBattle ||
                killerSlot < 1 || killerSlot > arenaOpponents.Count) return false;
            var committed = CommitArenaDefeat(killerSlot, 0);
            DrainMatchEvents();
            return committed;
        }
#endif

        private void OnOpponentFinished(GhostSessionFinishInfo info)
        {
            if (info != null) finishEventCount++;
        }

        private void OnBridgeError(GhostSessionErrorInfo error)
        {
            if (error == null) return;
            lastBridgeMessage = string.IsNullOrEmpty(error.Code) ? error.Message : error.Code;
        }

        private void CaptureLocalState()
        {
            if (localSampler == null) return;
            var position = session.AperturePosition;
            localSampler.Capture(matchElapsedSeconds, position.x, position.z, session.VisualDiameter,
                session.ScoreHalfUnits, session.BoostActive);
            if (asyncArenaActive) return;
            while (committedSampleCount < localSampler.Count)
            {
                QueueCommit(localSampler.GetSample(committedSampleCount));
                committedSampleCount++;
            }
        }

        private void QueueCommit(GhostSample sample)
        {
            if (!bridge.IsReady) return;
            var payload = GhostRecordingCodec.SerializeSample(sample);
            var estimatedBytes = Encoding.UTF8.GetByteCount(payload) + CommitEnvelopeOverheadBytes;
            if (bridge.CommittedSessionBytes + estimatedBytes + ReservedPushBytes > recordingBudgetBytes) return;
            pendingCommits.Add(bridge.Commit(payload));
        }

        private void UpdateGhostActors(float deltaTime)
        {
            for (var index = 0; index < actors.Count; index++)
                actors[index].PrepareFrame(matchElapsedSeconds, respawnProtectionSeconds,
                    postProtectionPacifiedSeconds, turboColor, deltaTime);

            // A partial tap does not buy a full-reserve immunity window. Dwell continues while
            // boosting and can turn into a pursuit as soon as an early release occurs. Only
            // actually exhausting the reserve grants a short hand-off grace period.
            if (session.TurboExhausted && !turboWasExhausted)
                noPlayerAggroUntil = Mathf.Max(noPlayerAggroUntil,
                    matchElapsedSeconds + ProductionTurboExhaustionGraceSeconds);
            turboWasExhausted = session.TurboExhausted;

            var pursuer = FindPursuer();
            if (pursuer != null)
            {
                if (pursuer.Phase == GhostActorPhase.PursuingPlayer)
                    AdvancePlayerPursuit(pursuer, deltaTime);
                else
                    AdvanceBotPursuit(pursuer, deltaTime);
                return;
            }

            if (matchElapsedSeconds >= noPlayerAggroUntil)
            {
                if (TryStartPlayerPursuit(deltaTime, !session.BoostActive) ||
                    HasPlayerAggroDwell())
                    return;
            }
            else
            {
                ResetPlayerAggroDwell();
            }
            if (matchElapsedSeconds >= nextBotHuntAllowedAt) TryStartBotPursuit();
        }

        public int CopyActiveLivingTrafficThreats(
            LivingTrafficThreatSnapshot[] destination,
            int startIndex)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (startIndex < 0 || startIndex > destination.Length)
                throw new ArgumentOutOfRangeException(nameof(startIndex));

            var count = startIndex;
            for (var index = 0; index < actors.Count && count < destination.Length; index++)
            {
                var actor = actors[index];
                if (!actor.IsActive) continue;
                destination[count++] = new LivingTrafficThreatSnapshot(
                    actor.Position,
                    actor.EstimatedVelocity,
                    actor.Diameter * 0.5f);
            }
            return count;
        }

        private GhostReplayActor FindPursuer()
        {
            for (var index = 0; index < actors.Count; index++)
                if (actors[index].Phase == GhostActorPhase.PursuingPlayer ||
                    actors[index].Phase == GhostActorPhase.PursuingGhost)
                    return actors[index];
            return null;
        }

        private void AdvancePlayerPursuit(GhostReplayActor actor, float deltaTime)
        {
            var edgeDistance = EdgeDistance(actor.Position, actor.Diameter,
                session.AperturePosition, session.VisualDiameter);
            if (!actor.IsLargerThan(session.VisualDiameter, requiredDiameterAdvantage) ||
                actor.PursuitAge(matchElapsedSeconds) >= playerPursuitSeconds ||
                edgeDistance >= playerEscapeEdgeDistanceMetres)
            {
                actor.EndPursuit(matchElapsedSeconds, playerPursuitCooldownSeconds,
                    replayReturnSeconds);
                return;
            }

            actor.AdvanceToward(session.AperturePosition,
                session.BaseSpeedMetresPerSecond * playerPursuitSpeedMultiplier,
                deltaTime, replayLeashMetres);
        }

        private void AdvanceBotPursuit(GhostReplayActor actor, float deltaTime)
        {
            var target = actor.PursuitTarget;
            if (target == null || !target.CanResolveContact ||
                !actor.IsLargerThan(target.Diameter, botDiameterAdvantageMetres) ||
                actor.PursuitAge(matchElapsedSeconds) >= botPursuitSeconds)
            {
                actor.EndPursuit(matchElapsedSeconds, botTargetCooldownSeconds,
                    replayReturnSeconds);
                nextBotHuntAllowedAt = matchElapsedSeconds + replayReturnSeconds;
                return;
            }

            actor.AdvanceToward(target.Position,
                session.BaseSpeedMetresPerSecond * botPursuitSpeedMultiplier,
                deltaTime, botReplayLeashMetres);
        }

        private bool TryStartPlayerPursuit(float deltaTime, bool canBeginPursuit)
        {
            GhostReplayActor candidate = null;
            var closestEdgeDistance = float.PositiveInfinity;
            for (var index = 0; index < actors.Count; index++)
            {
                var actor = actors[index];
                if (!actor.CanStartPursuit(matchElapsedSeconds) ||
                    !actor.IsLargerThan(session.VisualDiameter, requiredDiameterAdvantage))
                    continue;
                var edgeDistance = EdgeDistance(actor.Position, actor.Diameter,
                    session.AperturePosition, session.VisualDiameter);
                if (edgeDistance > playerAggroEdgeRangeMetres || edgeDistance >= closestEdgeDistance)
                    continue;
                candidate = actor;
                closestEdgeDistance = edgeDistance;
            }

            for (var index = 0; index < actors.Count; index++)
            {
                var actor = actors[index];
                if (actor == candidate) actor.AccumulatePlayerAggro(deltaTime);
                else actor.ResetPlayerAggro();
            }
            if (candidate == null || candidate.PlayerAggroSeconds < playerAggroDwellSeconds ||
                !canBeginPursuit)
                return false;
            candidate.BeginPlayerPursuit(matchElapsedSeconds);
            nextStandingsRefreshAt = 0f;
            return true;
        }

        private void ResetPlayerAggroDwell()
        {
            for (var index = 0; index < actors.Count; index++) actors[index].ResetPlayerAggro();
        }

        private bool HasPlayerAggroDwell()
        {
            for (var index = 0; index < actors.Count; index++)
                if (actors[index].PlayerAggroSeconds > 0f) return true;
            return false;
        }

        private void TryStartBotPursuit()
        {
            GhostReplayActor bestAttacker = null;
            GhostReplayActor bestTarget = null;
            var closestEdgeDistance = float.PositiveInfinity;
            for (var attackerIndex = 0; attackerIndex < actors.Count; attackerIndex++)
            {
                var attacker = actors[attackerIndex];
                if (!attacker.CanStartBotPursuit(matchElapsedSeconds, botPursuitsPerLife)) continue;
                for (var targetIndex = 0; targetIndex < actors.Count; targetIndex++)
                {
                    if (attackerIndex == targetIndex) continue;
                    var target = actors[targetIndex];
                    if (!target.CanBeBotTarget(matchElapsedSeconds) ||
                        !attacker.IsLargerThan(target.Diameter, botDiameterAdvantageMetres))
                        continue;
                    var edgeDistance = EdgeDistance(attacker.Position, attacker.Diameter,
                        target.Position, target.Diameter);
                    if (edgeDistance > botAggroEdgeRangeMetres || edgeDistance >= closestEdgeDistance)
                        continue;
                    bestAttacker = attacker;
                    bestTarget = target;
                    closestEdgeDistance = edgeDistance;
                }
            }

            if (bestAttacker == null || bestTarget == null) return;
            bestAttacker.BeginBotPursuit(bestTarget, matchElapsedSeconds);
            bestTarget.ProtectFromRetargeting(matchElapsedSeconds + botTargetCooldownSeconds);
            nextStandingsRefreshAt = 0f;
        }

        private bool ResolveContacts()
        {
            var playerPosition = session.AperturePosition;
            for (var index = 0; index < actors.Count; index++)
            {
                var actor = actors[index];
                if (!actor.CanResolveContact) continue;
                var outcome = GhostBattleRules.ResolveContact(
                    CentreDistance(actor.Position, playerPosition), session.VisualDiameter,
                    actor.Diameter, requiredDiameterAdvantage);
                if (outcome == GhostContactOutcome.PlayerDefeatsGhost)
                {
                    actor.Defeat(matchElapsedSeconds, respawnDelaySeconds);
                    session.TryCommitGhostDefeat(actor.Id, ghostDefeatRewardHalfUnits);
                    RecordHudDefeat(HudLocalPlayerId, actor.Id);
                    nextStandingsRefreshAt = 0f;
                }
                else if (outcome == GhostContactOutcome.GhostDefeatsPlayer &&
                         actor.Phase == GhostActorPhase.PursuingPlayer &&
                         actor.PursuitAge(matchElapsedSeconds) >= lethalWarningSeconds)
                {
                    RecordHudDefeat(actor.Id, HudLocalPlayerId);
                    FinishGhostMatch(false);
                    return true;
                }
            }

            ResolveBotContact();
            return false;
        }

        private void ResolveBotContact()
        {
            var attacker = FindPursuer();
            if (attacker == null || attacker.Phase != GhostActorPhase.PursuingGhost) return;
            var target = attacker.PursuitTarget;
            if (!attacker.CanResolveContact || target == null || !target.CanResolveContact) return;
            if (attacker.PursuitAge(matchElapsedSeconds) < botContactCommitSeconds) return;
            var outcome = GhostBattleRules.ResolveContact(
                CentreDistance(attacker.Position, target.Position), target.Diameter,
                attacker.Diameter, botDiameterAdvantageMetres);
            if (outcome != GhostContactOutcome.GhostDefeatsPlayer) return;

            target.Defeat(matchElapsedSeconds, respawnDelaySeconds);
            RecordHudDefeat(attacker.Id, target.Id);
            attacker.AddBattleBonus(botDefeatBonusHalfUnits, botBonusCapHalfUnits);
            attacker.EnterRecovery(matchElapsedSeconds, botPacifiedSeconds, replayReturnSeconds);
            nextBotHuntAllowedAt = matchElapsedSeconds + botPacifiedSeconds;
            nextStandingsRefreshAt = 0f;
        }

        private static float CentreDistance(Vector3 left, Vector3 right)
        {
            var deltaX = left.x - right.x;
            var deltaZ = left.z - right.z;
            return Mathf.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
        }

        private static float EdgeDistance(Vector3 leftPosition, float leftDiameter,
            Vector3 rightPosition, float rightDiameter)
        {
            return Mathf.Max(0f, CentreDistance(leftPosition, rightPosition) -
                                 (leftDiameter + rightDiameter) * 0.5f);
        }

        private async void FinishGhostMatch(bool playerSurvived)
        {
            if (finishing || !matchRunning) return;
            var run = matchRun;
            // A finish that did not come from a domain outcome (for example the legacy reflective
            // path) abandons the run so its identity can never commit twice or save later.
            if (run != null && run.Phase != MatchPhase.Terminal) run.Abandon();
            finishing = true;
            matchRunning = false;
            var generation = flowGeneration;
            CaptureLocalState();

            opponentScoreScratch.Clear();
            var topOpponentScore = 0;
            for (var index = 0; index < actors.Count; index++)
            {
                var score = Mathf.Max(0, actors[index].ScoreHalfUnits);
                opponentScoreScratch.Add(score);
                topOpponentScore = Mathf.Max(topOpponentScore, score);
            }

            lastOutcome = GhostBattleRules.DetermineMatchOutcome(playerSurvived,
                session.ScoreHalfUnits, opponentScoreScratch);
            // The terminal guard above commits once, before asynchronous saving or scene changes.
            if (lastOutcome == GhostMatchOutcome.Victory) MatchVictoryCommitted?.Invoke();
            SaveBestScore(session.ScoreHalfUnits);
            approvedResultPresentation?.CaptureBackdrop();
            session.EndExternalMatch(lastOutcome == GhostMatchOutcome.Defeat);
            session.enabled = false;
            // Ghost Battle owns its terminal surface. Hide the generic round result that
            // EndExternalMatch activates so covered buttons cannot remain focusable/active.
            if (hud.ResultPanel != null) hud.ResultPanel.SetActive(false);

            timerPanel.SetActive(false);
            ghostResultPanel.SetActive(true);
            EventSystem.current?.SetSelectedGameObject(null);
            lastTopOpponentScore = topOpponentScore;
            resultSaving = true;
            resultTitleText.text = Localized(lastOutcome == GhostMatchOutcome.Victory
                ? UiTextKey.Victory
                : UiTextKey.Defeat);
            resultSummaryText.text = BuildResultSummary(topOpponentScore, true);
            bestScoreText.text = FormatLocalized(UiTextKey.LocalBestFormat,
                FormatHalfUnits(localBestScoreHalfUnits));
            hud.SetMatchContext(false, string.Empty, string.Empty);
            hud.SetGameplayHudSuppressed(true);
            playAgainButton.interactable = false;
            homeButton.interactable = false;

            try
            {
                if (asyncArenaActive)
                    await SaveCompletedAsyncArena(generation, run);
                else
                {
                    if (pendingCommits.Count > 0) await Task.WhenAll(pendingCommits.ToArray());
                    if (bridge.IsReady) await bridge.Push(ArenaReplayPayload.SaveMeta(
                        ArenaReplayPayload.MapKey(gameObject.scene.path), session.ScoreHalfUnits));
                }
            }
            catch (Exception exception)
            {
                // A stale continuation mutates nothing of the newer run's UI state.
                if (this != null && generation == flowGeneration)
                    lastBridgeMessage = "save-exception: " + exception.GetType().Name;
            }

            if (this == null || generation != flowGeneration) return;
            try
            {
                resultSummaryText.text = BuildResultSummary(topOpponentScore, false);
                playAgainButton.interactable = true;
                homeButton.interactable = true;
                SelectDefaultNavigation(playAgainButton);
            }
            finally
            {
                // Generation already matched here, so releasing the flags can only un-wedge this
                // run's own result flow — never a newer run's.
                finishing = false;
                resultSaving = false;
            }
        }

        private string BuildResultSummary(int topOpponentScore, bool saving)
        {
            var provider = Localized(initUsedFallback ? UiTextKey.OfflineRivals : UiTextKey.YandexRivals);
            if (asyncArenaActive)
            {
                var russian = hud.UiLocalization != null && hud.UiLocalization.ActiveLocale.StartsWith("ru");
                var state = saving ? (russian ? "Сохранение записи…" : "Saving recording…")
                    : asyncUploadSucceeded ? (russian ? "Запись отправлена в Яндекс" : "Recording uploaded to Yandex")
                    : (russian ? "Запись не отправлена" : "Recording not uploaded");
                return FormatLocalized(UiTextKey.ResultSummaryFormat,
                    FormatHalfUnits(session.ScoreHalfUnits), FormatHalfUnits(topOpponentScore),
                    russian ? "Записи и боты" : "Recordings and bots", state);
            }
            var suffix = Localized(saving ? UiTextKey.SavingSession : UiTextKey.SessionSaved);
            if (!string.IsNullOrEmpty(lastBridgeMessage) && initUsedFallback)
                suffix = Localized(UiTextKey.OfflineResultSaved);
            return FormatLocalized(UiTextKey.ResultSummaryFormat,
                FormatHalfUnits(session.ScoreHalfUnits), FormatHalfUnits(topOpponentScore), provider, suffix);
        }

        private void UpdateMatchUi()
        {
            var remaining = Mathf.CeilToInt(RemainingSeconds);
            var hudChanged = false;
            if (remaining != renderedRemainingSeconds)
            {
                renderedRemainingSeconds = remaining;
                timerText.text = FormatLocalized(UiTextKey.MatchTimerFormat,
                    remaining / 60, remaining % 60);
                hudChanged = true;
            }

            var scoreHalfUnits = session.ScoreHalfUnits;
            var activeGhostCount = ActiveGhostCount;
            if (scoreHalfUnits != renderedStatusScoreHalfUnits ||
                activeGhostCount != renderedActiveGhostCount)
            {
                renderedStatusScoreHalfUnits = scoreHalfUnits;
                renderedActiveGhostCount = activeGhostCount;
                var provider = Localized(initUsedFallback
                    ? UiTextKey.OfflineStatus
                    : UiTextKey.YandexStatus);
                liveStatusText.text = FormatLocalized(UiTextKey.MatchStatusFormat,
                    FormatHalfUnits(scoreHalfUnits), activeGhostCount, provider);
                hudChanged = true;
            }

            if (RefreshStandingsIfDue()) hudChanged = true;
            if (hudChanged)
                hud.SetGhostBattleContext(true, timerText.text, liveStatusText.text,
                    liveStandingsText);
        }

        private bool RefreshStandingsIfDue()
        {
            if (!string.IsNullOrEmpty(liveStandingsText) &&
                matchElapsedSeconds + 0.0001f < nextStandingsRefreshAt)
                return false;
            nextStandingsRefreshAt = matchElapsedSeconds + ProductionStandingsRefreshSeconds;
            var compact = Screen.width /
                          Mathf.Max(1f, GameplayHudPresenter.BrowserDevicePixelRatio()) < 700f;
            var signature = ComputeStandingsSignature(compact);
            if (!string.IsNullOrEmpty(liveStandingsText) &&
                signature == renderedStandingsSignature)
                return false;
            renderedStandingsSignature = signature;

            standingsScratch.Clear();
            // The compact app bar already shows the local score in the adjacent score cell.
            // Omitting that duplicate leaves enough room for all three rivals at the 14 px floor.
            if (!compact)
                standingsScratch.Add(new StandingEntry(-1, session.ScoreHalfUnits, true,
                    GhostActorPhase.Roaming, 0f));
            for (var index = 0; index < actors.Count; index++)
            {
                var actor = actors[index];
                standingsScratch.Add(new StandingEntry(actor.DisplayNumber, actor.ScoreHalfUnits,
                    actor.Phase != GhostActorPhase.Dormant, actor.Phase, actor.ActivationSeconds));
            }
            standingsScratch.Sort(CompareStandings);

            standingsBuilder.Clear();
            for (var index = 0; index < standingsScratch.Count; index++)
            {
                if (index > 0) standingsBuilder.Append(compact ? "·" : " | ");
                AppendStanding(standingsScratch[index], compact);
            }
            liveStandingsText = standingsBuilder.ToString();
            return true;
        }

        private int ComputeStandingsSignature(bool compact)
        {
            unchecked
            {
                var signature = compact ? 23 : 29;
                if (!compact) signature = signature * 31 + session.ScoreHalfUnits;
                for (var index = 0; index < actors.Count; index++)
                {
                    var actor = actors[index];
                    signature = signature * 31 + actor.DisplayNumber;
                    signature = signature * 31 + actor.ScoreHalfUnits;
                    signature = signature * 31 + (int)actor.Phase;
                    if (actor.Phase == GhostActorPhase.Dormant)
                        signature = signature * 31 + Mathf.Max(0,
                            Mathf.CeilToInt(actor.ActivationSeconds - matchElapsedSeconds));
                }
                return signature;
            }
        }

        private void InvalidateMatchUi()
        {
            renderedRemainingSeconds = int.MinValue;
            renderedStatusScoreHalfUnits = int.MinValue;
            renderedActiveGhostCount = int.MinValue;
            renderedStandingsSignature = int.MinValue;
            nextStandingsRefreshAt = 0f;
            liveStandingsText = string.Empty;
        }

        private void AppendStanding(StandingEntry standing, bool compact)
        {
            if (standing.DisplayNumber < 0)
            {
                standingsBuilder.Append('P');
                standingsBuilder.Append(compact ? ':' : ' ');
                standingsBuilder.Append(FormatHalfUnits(standing.ScoreHalfUnits));
                return;
            }

            if (standing.Phase == GhostActorPhase.PursuingPlayer) standingsBuilder.Append('!');
            else if (standing.Phase == GhostActorPhase.PursuingGhost) standingsBuilder.Append('>');
            else if (standing.Phase == GhostActorPhase.Respawning) standingsBuilder.Append('~');
            else if (standing.Phase == GhostActorPhase.SpawnProtected) standingsBuilder.Append('+');
            standingsBuilder.Append('G');
            standingsBuilder.Append(standing.DisplayNumber);
            if (standing.Phase == GhostActorPhase.Dormant)
            {
                standingsBuilder.Append(compact ? ' ' : '@');
                standingsBuilder.Append(Mathf.Max(0,
                    Mathf.CeilToInt(standing.ActivationSeconds - matchElapsedSeconds)));
                standingsBuilder.Append('s');
                return;
            }
            standingsBuilder.Append(' ');
            standingsBuilder.Append(FormatHalfUnits(standing.ScoreHalfUnits));
        }

        private static int CompareStandings(StandingEntry left, StandingEntry right)
        {
            var availability = right.HasEnteredMatch.CompareTo(left.HasEnteredMatch);
            if (availability != 0) return availability;
            var score = right.ScoreHalfUnits.CompareTo(left.ScoreHalfUnits);
            if (score != 0) return score;
            return left.DisplayNumber.CompareTo(right.DisplayNumber);
        }

        private void CreateGhostActors(GhostSessionOpponent[] opponents)
        {
            var count = Mathf.Clamp(opponents?.Length ?? 0, 0, opponentCount);
            for (var index = 0; index < count; index++)
            {
                var opponent = opponents[index];
                var id = string.IsNullOrWhiteSpace(opponent?.Id) ? "opponent-" + (index + 1) : opponent.Id;
                hudOpponentNames[id] = string.IsNullOrWhiteSpace(opponent?.Player?.Name)
                    ? "BOT-" + (index + 1).ToString("00") : opponent.Player.Name;
                var track = BuildTrack(id, opponent?.Timeline, index, out var progressProfile);
                actors.Add(new GhostReplayActor(id, index + 1, ActivationSeconds(index), track,
                    ghostActorContainer, session.ApertureVisualRoot, GhostColor(index),
                    session.AperturePosition.y, progressProfile));
            }

            for (var index = count; index < opponentCount; index++)
            {
                var id = "offline-rival-" + (index + 1);
                hudOpponentNames[id] = "BOT-" + (index + 1).ToString("00");
                actors.Add(new GhostReplayActor(id, index + 1, ActivationSeconds(index),
                    BuildFallbackTrack(id, index), ghostActorContainer, session.ApertureVisualRoot,
                    GhostColor(index), session.AperturePosition.y, session.GrowthProfile));
                initUsedFallback = true;
            }
        }

        private float ActivationSeconds(int index)
        {
            if (opponentActivationSeconds == null || opponentActivationSeconds.Length == 0) return 0f;
            return opponentActivationSeconds[Mathf.Clamp(index, 0, opponentActivationSeconds.Length - 1)];
        }

        private GhostReplayTrack BuildTrack(string id, GhostSessionTimelineEntry[] timeline, int opponentIndex,
            out GrowthProfileId progressProfile)
        {
            // External recordings carry their own diameter, but no City growth/profile metadata.
            progressProfile = GrowthProfileId.Classic;
            var decoded = new List<GhostSample>(timeline?.Length ?? 0);
            if (timeline != null)
            {
                for (var index = 0; index < timeline.Length; index++)
                {
                    var entry = timeline[index];
                    if (entry == null) continue;
                    if (GhostRecordingCodec.TryDeserializeSample(entry.PayloadJson,
                            entry.TimeMs * 0.001f, out var compact))
                    {
                        decoded.Add(compact);
                        continue;
                    }
                    if (TryReadLegacySample(entry, out var legacy)) decoded.Add(legacy);
                }
            }

            if (decoded.Count == 0)
            {
                initUsedFallback = true;
                progressProfile = session.GrowthProfile;
                return BuildFallbackTrack(id, opponentIndex);
            }

            decoded.Sort((left, right) => left.TimeSeconds.CompareTo(right.TimeSeconds));
            var normalized = new List<GhostSample>(decoded.Count + 1);
            var origin = decoded[0].TimeSeconds;
            for (var index = 0; index < decoded.Count; index++)
            {
                var time = Mathf.Max(0f, decoded[index].TimeSeconds - origin);
                var sample = decoded[index].WithTime(time);
                // Old recordings may contain the removed smallest size. Apply the same
                // playable minimum before replay, so combat and visuals agree.
                if (sample.Diameter < GrowthCurve.DiameterForLevel(1, progressProfile))
                    sample = new GhostSample(time, sample.X, sample.Z,
                        GrowthCurve.DiameterForLevel(1, progressProfile), sample.Score, sample.Turbo);
                if (normalized.Count > 0 &&
                    Mathf.Abs(normalized[normalized.Count - 1].TimeSeconds - time) <= 0.0005f)
                    normalized[normalized.Count - 1] = sample;
                else
                    normalized.Add(sample);
            }
            if (normalized.Count == 1 || normalized[normalized.Count - 1].TimeSeconds < matchDurationSeconds)
                normalized.Add(normalized[normalized.Count - 1].WithTime(matchDurationSeconds));
            return new GhostReplayTrack(id, new GhostRecording(normalized));
        }

        private GhostReplayTrack BuildFallbackTrack(string id, int opponentIndex)
        {
            const int samplesPerSecondForFallback = 4;
            var count = Mathf.CeilToInt(matchDurationSeconds * samplesPerSecondForFallback) + 1;
            var samples = new List<GhostSample>(count);
            var spawn = session.SpawnXZ;
            var seedPhase = (mockSeed % 997) * 0.001f + opponentIndex * 2.0944f;
            for (var sampleIndex = 0; sampleIndex < count; sampleIndex++)
            {
                var time = Mathf.Min(matchDurationSeconds, sampleIndex / (float)samplesPerSecondForFallback);
                var turbo = Mathf.Repeat(time + opponentIndex * 2.1f, 12f) < 2.8f;
                var angularSpeed = turbo ? 0.31f : 0.21f;
                var angle = seedPhase + time * angularSpeed;
                var radius = 4.5f + opponentIndex * 1.35f;
                var x = spawn.x + Mathf.Cos(angle) * radius;
                var z = spawn.y + 4.2f + Mathf.Sin(angle * 0.87f) * (radius * 0.72f);
                var score = Mathf.Max(0, Mathf.RoundToInt(time * (3.2f + opponentIndex * 0.85f)));
                var diameter = GrowthCurve.DiameterForLevel(
                    GrowthCurve.LevelFor(score, session.GrowthProfile), session.GrowthProfile);
                samples.Add(new GhostSample(time, x, z, diameter, score, turbo));
            }
            return new GhostReplayTrack(id, new GhostRecording(samples));
        }

        private static bool TryReadLegacySample(GhostSessionTimelineEntry entry, out GhostSample sample)
        {
            sample = default;
            try
            {
                var state = JsonUtility.FromJson<LegacyGhostState>(entry.PayloadJson);
                if (state == null || state.v != 1 || state.size <= 0f || state.score < 0) return false;
                sample = new GhostSample(entry.TimeMs * 0.001f, state.x, state.z, state.size,
                    state.score, state.turbo);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private Color GhostColor(int index)
        {
            return ghostColors[Mathf.Abs(index) % ghostColors.Length];
        }

        private void ClearGhostActors()
        {
            LocalDefeatCount = 0;
            hudDefeats.Clear();
            hudOpponentNames.Clear();
            for (var index = 0; index < actors.Count; index++) actors[index].Dispose();
            actors.Clear();
            InvalidateMatchUi();
        }

        private int CountActorsInPhase(GhostActorPhase phase)
        {
            var count = 0;
            for (var index = 0; index < actors.Count; index++)
                if (actors[index].Phase == phase) count++;
            return count;
        }

        private void CacheResponsiveUi()
        {
            resultCard = ghostResultPanel.transform.Find("ResultCard") as RectTransform;
            timerCard = timerPanel.transform as RectTransform;
            approvedResultPresentation =
                ghostResultPanel.GetComponent<ApprovedGhostResultPresentation>();
            if (approvedResultPresentation == null)
                approvedResultPresentation =
                    ghostResultPanel.AddComponent<ApprovedGhostResultPresentation>();
            approvedResultPresentation.Initialize(ghostResultPanel.transform as RectTransform,
                resultCard, resultTitleText, resultSummaryText, bestScoreText,
                playAgainButton, homeButton);
        }

        private void CacheLocalizedUi()
        {
            playAgainButtonText = playAgainButton.GetComponentInChildren<Text>(true);
            homeButtonText = homeButton.GetComponentInChildren<Text>(true);
        }

        private void RefreshLocalizedUi()
        {
            ApplyLocalizedFonts();
            if (playAgainButtonText != null) playAgainButtonText.text = Localized(UiTextKey.PlayAgain);
            if (homeButtonText != null) homeButtonText.text = Localized(UiTextKey.Home);
            if (mode == GhostBattleMode.GhostBattle && matchRunning)
            {
                InvalidateMatchUi();
                UpdateMatchUi();
            }
            if (ghostResultPanel != null && ghostResultPanel.activeSelf)
            {
                resultTitleText.text = Localized(lastOutcome == GhostMatchOutcome.Victory
                    ? UiTextKey.Victory
                    : UiTextKey.Defeat);
                resultSummaryText.text = BuildResultSummary(lastTopOpponentScore, resultSaving);
                bestScoreText.text = FormatLocalized(UiTextKey.LocalBestFormat,
                    FormatHalfUnits(localBestScoreHalfUnits));
            }
            ApplyResponsiveUi(true);
        }

        private void ApplyResponsiveUi(bool force)
        {
            var size = new Vector2Int(Screen.width, Screen.height);
            if (!force && size == lastUiScreenSize) return;
            lastUiScreenSize = size;
            var browserPixelRatio = GameplayHudPresenter.BrowserDevicePixelRatio();
            var cssWidth = size.x / browserPixelRatio;
            var cssHeight = size.y / browserPixelRatio;
            var landscape = cssWidth > cssHeight;
            var tabletPortrait = cssHeight > cssWidth && cssWidth >= 700f && cssHeight >= 900f;
            var interactionCanvasScale = GameplayHudPresenter.ExpectedCanvasScale(size.x, size.y) /
                                         browserPixelRatio;
            foreach (var button in new[] { playAgainButton, homeButton })
                button?.GetComponent<FriendlyPauseSelectableFeedback>()
                    ?.SetInteractionCanvasScale(interactionCanvasScale);
            approvedResultPresentation?.Apply(cssWidth, cssHeight,
                1f / Mathf.Max(.0001f, interactionCanvasScale));
            if (timerCard != null)
            {
                timerCard.anchorMin = timerCard.anchorMax = new Vector2(0.5f, 1f);
                timerCard.pivot = new Vector2(0.5f, 1f);
                timerCard.sizeDelta = new Vector2(264f, 64f);
                timerCard.anchoredPosition = new Vector2(0f, landscape ? -24f : -112f);
                timerCard.localScale = Vector3.one * (tabletPortrait ? 0.82f : 1f);
            }
        }

        private string FormatHalfUnits(int halfUnits)
        {
            var culture = hud != null && hud.UiLocalization != null
                ? hud.UiLocalization.NumberCulture
                : CultureInfo.InvariantCulture;
            return (halfUnits * 0.5f).ToString(halfUnits % 2 == 0 ? "0" : "0.0",
                culture);
        }

        private void ApplyLocalizedFonts()
        {
            var localization = hud == null ? null : hud.UiLocalization;
            if (localization == null) return;
            localization.ApplyLocalizedFont(timerText, UiFontRole.Strong);
            localization.ApplyLocalizedFont(liveStatusText, UiFontRole.Body);
            localization.ApplyLocalizedFont(resultTitleText, UiFontRole.Display);
            localization.ApplyLocalizedFont(resultSummaryText, UiFontRole.Body);
            localization.ApplyLocalizedFont(bestScoreText, UiFontRole.Strong);
            localization.ApplyLocalizedFont(playAgainButtonText, UiFontRole.Strong);
            localization.ApplyLocalizedFont(homeButtonText, UiFontRole.Strong);
        }

        private void UpdateMatchUiVisibility()
        {
            if (timerPanel.activeSelf) timerPanel.SetActive(false);
        }

        private void SelectDefaultNavigation(Selectable defaultSelection)
        {
            navigationDefault = defaultSelection;
            navigationInputArmed = false;
            if (EventSystem.current == null || defaultSelection == null ||
                !defaultSelection.IsActive() || !defaultSelection.IsInteractable())
                return;
            EventSystem.current.SetSelectedGameObject(defaultSelection.gameObject);
        }

        private static float ReadNavigationMagnitude()
        {
            return Mathf.Max(Mathf.Abs(Input.GetAxisRaw("Horizontal")),
                Mathf.Abs(Input.GetAxisRaw("Vertical")));
        }

        private string Localized(UiTextKey key)
        {
            return hud != null && hud.UiLocalization != null
                ? hud.UiLocalization.Get(key)
                : UiTextCatalog.Get(UiTextCatalog.FallbackLocale, key);
        }

        private string FormatLocalized(UiTextKey key, params object[] values)
        {
            var culture = hud != null && hud.UiLocalization != null
                ? hud.UiLocalization.NumberCulture
                : CultureInfo.InvariantCulture;
            return string.Format(culture, Localized(key), values);
        }

        private static Text FindText(Transform root, string targetName)
        {
            if (root == null) return null;
            var labels = root.GetComponentsInChildren<Text>(true);
            for (var index = 0; index < labels.Length; index++)
                if (string.Equals(labels[index].name, targetName, StringComparison.Ordinal))
                    return labels[index];
            return null;
        }

        private static void SetCenteredRect(RectTransform rect, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = Vector2.zero;
        }

        private readonly struct StandingEntry
        {
            public StandingEntry(int displayNumber, int scoreHalfUnits, bool hasEnteredMatch,
                GhostActorPhase phase, float activationSeconds)
            {
                DisplayNumber = displayNumber;
                ScoreHalfUnits = scoreHalfUnits;
                HasEnteredMatch = hasEnteredMatch;
                Phase = phase;
                ActivationSeconds = activationSeconds;
            }

            public int DisplayNumber { get; }
            public int ScoreHalfUnits { get; }
            public bool HasEnteredMatch { get; }
            public GhostActorPhase Phase { get; }
            public float ActivationSeconds { get; }
        }

        [Serializable]
        private sealed class LegacyGhostState
        {
            public int v;
            public float x;
            public float z;
            public float size;
            public int score;
            public bool turbo;
        }

        private sealed class GhostReplayActor : IDisposable
        {
            private const float MaximumTrafficPredictionSpeedMetresPerSecond = 12f;
            private static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");
            private static readonly int ColorProperty = Shader.PropertyToID("_Color");

            private readonly GhostReplayTrack track;
            private readonly GrowthProfileId progressProfile;
            private readonly GameObject root;
            private readonly Transform visual;
            private readonly List<GameObject> progressSegments = new List<GameObject>(24);
            private readonly List<Renderer> tintedRenderers = new List<Renderer>(25);
            private readonly MaterialPropertyBlock propertyBlock = new MaterialPropertyBlock();
            private readonly Color normalColor;
            private readonly float rootY;
            private Vector3 replayAnchor;
            private Vector3 replayOffset;
            private GhostReplayActor pursuitTarget;
            private float phaseUntil;
            private float returnStartedAt;
            private float returnUntil;
            private Vector3 returnStartOffset;
            private float nextPursuitAt;
            private float targetProtectedUntil;
            private float pursuitStartedAt;
            private float playerAggroSeconds;
            private int replayScoreHalfUnits;
            private int battleBonusHalfUnits;
            private int botPursuitsThisLife;
            private Vector3 estimatedVelocity;
            private bool lastHighlighted;
            private bool tintInitialized;
            private int lastProgressCount = -1;
            private bool ownsVisualRoot = true;

            public GhostReplayActor(string id, int displayNumber, float activationSeconds,
                GhostReplayTrack replayTrack, Transform container, Transform sourceVisual,
                Color color, float actorRootY, GrowthProfileId growthProfile,
                GhostReplayActor reusable = null)
            {
                Id = id;
                DisplayNumber = displayNumber;
                ActivationSeconds = activationSeconds;
                track = replayTrack ?? throw new ArgumentNullException(nameof(replayTrack));
                progressProfile = growthProfile;
                normalColor = color;
                rootY = actorRootY;
                var donatedRoot = reusable == null ? null : reusable.ReleaseVisualOwnership();
                if (donatedRoot != null)
                {
                    // The predecessor already stripped and cached this exact hierarchy;
                    // adopt it and restore the constructor's fresh presentation state.
                    root = donatedRoot;
                    visual = reusable.visual;
                    progressSegments.AddRange(reusable.progressSegments);
                    tintedRenderers.AddRange(reusable.tintedRenderers);
                    for (var index = 0; index < progressSegments.Count; index++)
                        progressSegments[index].SetActive(false);
                    visual.localScale = sourceVisual.localScale;
                    ApplyTint(normalColor);
                }
                else
                {
                    root = new GameObject("Ghost_" + SanitizeName(id));
                    root.transform.SetParent(container, false);
                    root.transform.position = new Vector3(0f, rootY, 0f);
                    visual = UnityEngine.Object.Instantiate(sourceVisual.gameObject, root.transform, false).transform;
                    visual.name = "Visual";
                    StripInteractionComponents();
                    CachePresentationParts();
                }
                root.name = "Ghost_" + SanitizeName(id);
                root.transform.SetParent(container, false);
                root.transform.position = new Vector3(0f, rootY, 0f);
                Phase = GhostActorPhase.Dormant;
                root.SetActive(false);
            }

            public string Id { get; }
            public int DisplayNumber { get; }
            public float ActivationSeconds { get; }
            public GhostActorPhase Phase { get; private set; }
            public bool IsActive => Phase != GhostActorPhase.Dormant &&
                                    Phase != GhostActorPhase.Respawning;
            public bool CanResolveContact => IsActive && Phase != GhostActorPhase.SpawnProtected;
            public Vector3 Position => root == null ? Vector3.zero : root.transform.position;
            public Vector3 EstimatedVelocity => estimatedVelocity;
            public float Diameter { get; private set; } = GrowthCurve.DiameterForLevel(1);
            public int ScoreHalfUnits => replayScoreHalfUnits + battleBonusHalfUnits;
            public void SetArenaScore(int score) { replayScoreHalfUnits = score; battleBonusHalfUnits = 0; }
            public float PlayerAggroSeconds => playerAggroSeconds;
            public GhostReplayActor PursuitTarget => pursuitTarget;

            public void PrepareFrame(float matchTimeSeconds, float spawnProtectionSeconds,
                float postProtectionSeconds, Color pursuitTint, float deltaTime)
            {
                if (root == null) return;
                var wasPursuingPlayer = Phase == GhostActorPhase.PursuingPlayer;
                var wasPursuingGhost = Phase == GhostActorPhase.PursuingGhost;
                var previousWorldPosition = root.transform.position;
                var replayTime = Mathf.Max(0f, matchTimeSeconds - ActivationSeconds);
                var frame = track.Evaluate(replayTime);
                Diameter = frame.Diameter;
                replayScoreHalfUnits = frame.Score;
                replayAnchor = new Vector3(frame.X, rootY, frame.Z);
                if (wasPursuingPlayer || wasPursuingGhost)
                {
                    // Preserve the prior world position exactly. AdvanceToward applies the one
                    // authoritative world-space speed cap; a replay jump may temporarily leave the
                    // actor outside its leash, but can never teleport it back inside.
                    replayOffset = previousWorldPosition - replayAnchor;
                    replayOffset.y = 0f;
                }
                var ratio = frame.Diameter / GrowthCurve.BaseDiameter;
                visual.localScale = new Vector3(ratio, 1f, ratio);

                var progressCount = Mathf.Clamp(Mathf.CeilToInt(GrowthCurve.Progress01(frame.Score, progressProfile) *
                    progressSegments.Count), 0, progressSegments.Count);
                if (progressCount != lastProgressCount)
                {
                    for (var index = 0; index < progressSegments.Count; index++)
                        progressSegments[index].SetActive(index < progressCount);
                    lastProgressCount = progressCount;
                }

                if (Phase == GhostActorPhase.Dormant)
                {
                    replayOffset = Vector3.zero;
                    ApplyRootPosition();
                    if (matchTimeSeconds < ActivationSeconds)
                    {
                        estimatedVelocity = Vector3.zero;
                        root.SetActive(false);
                        UpdateTint(frame.Turbo, pursuitTint);
                        return;
                    }
                    BeginSpawnProtection(matchTimeSeconds, spawnProtectionSeconds,
                        postProtectionSeconds);
                }
                else if (Phase == GhostActorPhase.Respawning)
                {
                    if (matchTimeSeconds < phaseUntil)
                    {
                        estimatedVelocity = Vector3.zero;
                        root.SetActive(false);
                        UpdateTint(false, pursuitTint);
                        return;
                    }
                    replayOffset = Vector3.zero;
                    BeginSpawnProtection(matchTimeSeconds, spawnProtectionSeconds,
                        postProtectionSeconds);
                }

                if (Phase == GhostActorPhase.SpawnProtected && matchTimeSeconds >= phaseUntil)
                {
                    Phase = postProtectionSeconds > 0f
                        ? GhostActorPhase.Recovering
                        : GhostActorPhase.Roaming;
                    phaseUntil = matchTimeSeconds + postProtectionSeconds;
                    nextPursuitAt = Mathf.Max(nextPursuitAt, phaseUntil);
                    BeginReturn(matchTimeSeconds, postProtectionSeconds);
                }
                if (Phase == GhostActorPhase.Recovering)
                {
                    var duration = Mathf.Max(0.0001f, returnUntil - returnStartedAt);
                    var progress = Mathf.Clamp01((matchTimeSeconds - returnStartedAt) / duration);
                    replayOffset = Vector3.Lerp(returnStartOffset, Vector3.zero, progress);
                    if (matchTimeSeconds >= returnUntil) replayOffset = Vector3.zero;
                    if (matchTimeSeconds >= phaseUntil)
                    {
                        replayOffset = Vector3.zero;
                        Phase = GhostActorPhase.Roaming;
                    }
                }
                ApplyRootPosition();
                UpdateEstimatedVelocity(previousWorldPosition, deltaTime);
                root.SetActive(true);
                UpdateTint(frame.Turbo || Phase == GhostActorPhase.PursuingPlayer ||
                           Phase == GhostActorPhase.PursuingGhost, pursuitTint);
            }

            public void ApplyArenaFrame(Vector3 position, float diameter, int score, bool turbo,
                bool active, bool protectedSpawn, float deltaTime)
            {
                if (root == null) return;
                var previous = root.transform.position;
                replayAnchor = position;
                replayOffset = Vector3.zero;
                Diameter = diameter;
                replayScoreHalfUnits = score;
                battleBonusHalfUnits = 0;
                Phase = !active ? GhostActorPhase.Respawning : protectedSpawn
                    ? GhostActorPhase.SpawnProtected : GhostActorPhase.Roaming;
                visual.localScale = new Vector3(diameter / GrowthCurve.BaseDiameter, 1f, diameter / GrowthCurve.BaseDiameter);
                var count = Mathf.Clamp(Mathf.CeilToInt(GrowthCurve.Progress01(score, progressProfile) * progressSegments.Count), 0, progressSegments.Count);
                if (count != lastProgressCount)
                {
                    for (var i = 0; i < progressSegments.Count; i++) progressSegments[i].SetActive(i < count);
                    lastProgressCount = count;
                }
                ApplyRootPosition();
                UpdateEstimatedVelocity(previous, deltaTime);
                root.SetActive(active);
                UpdateTint(turbo, normalColor);
            }

            public bool IsLargerThan(float otherDiameter, float requiredAdvantage)
            {
                return Diameter > otherDiameter + requiredAdvantage;
            }

            public bool CanStartPursuit(float matchTimeSeconds)
            {
                return Phase == GhostActorPhase.Roaming && matchTimeSeconds >= nextPursuitAt;
            }

            public bool CanStartBotPursuit(float matchTimeSeconds, int maximumPursuitsPerLife)
            {
                return CanStartPursuit(matchTimeSeconds) &&
                       botPursuitsThisLife < maximumPursuitsPerLife;
            }

            public bool CanBeBotTarget(float matchTimeSeconds)
            {
                return Phase == GhostActorPhase.Roaming && matchTimeSeconds >= targetProtectedUntil;
            }

            public void AccumulatePlayerAggro(float deltaTime)
            {
                playerAggroSeconds += Mathf.Max(0f, deltaTime);
            }

            public void ResetPlayerAggro()
            {
                playerAggroSeconds = 0f;
            }

            public void BeginPlayerPursuit(float matchTimeSeconds)
            {
                if (!CanStartPursuit(matchTimeSeconds)) return;
                Phase = GhostActorPhase.PursuingPlayer;
                pursuitTarget = null;
                pursuitStartedAt = matchTimeSeconds;
                ResetPlayerAggro();
            }

            public void BeginBotPursuit(GhostReplayActor target, float matchTimeSeconds)
            {
                if (target == null || !CanStartPursuit(matchTimeSeconds)) return;
                Phase = GhostActorPhase.PursuingGhost;
                pursuitTarget = target;
                pursuitStartedAt = matchTimeSeconds;
                botPursuitsThisLife++;
                ResetPlayerAggro();
            }

            public void AdvanceToward(Vector3 worldTarget, float speedMetresPerSecond,
                float deltaTime, float maximumOffsetMetres)
            {
                if (root == null || deltaTime <= 0f) return;
                var previousWorldPosition = root.transform.position;
                var current = replayAnchor + replayOffset;
                worldTarget.y = rootY;
                var maximumStep = Mathf.Max(0f, speedMetresPerSecond) * deltaTime;
                var next = Vector3.MoveTowards(current, worldTarget, maximumStep);
                replayOffset = next - replayAnchor;
                replayOffset.y = 0f;
                if (replayOffset.sqrMagnitude > maximumOffsetMetres * maximumOffsetMetres)
                {
                    var leashPoint = replayAnchor + replayOffset.normalized * maximumOffsetMetres;
                    next = Vector3.MoveTowards(current, leashPoint, maximumStep);
                    replayOffset = next - replayAnchor;
                    replayOffset.y = 0f;
                }
                ApplyRootPosition();
                UpdateEstimatedVelocity(previousWorldPosition, deltaTime);
            }

            public float PursuitAge(float matchTimeSeconds)
            {
                return Phase == GhostActorPhase.PursuingPlayer ||
                       Phase == GhostActorPhase.PursuingGhost
                    ? Mathf.Max(0f, matchTimeSeconds - pursuitStartedAt)
                    : 0f;
            }

            public void EndPursuit(float matchTimeSeconds, float cooldownSeconds,
                float recoverySeconds)
            {
                if (Phase != GhostActorPhase.PursuingPlayer &&
                    Phase != GhostActorPhase.PursuingGhost)
                    return;
                pursuitTarget = null;
                Phase = GhostActorPhase.Recovering;
                phaseUntil = matchTimeSeconds + Mathf.Max(0f, recoverySeconds);
                BeginReturn(matchTimeSeconds, recoverySeconds);
                nextPursuitAt = Mathf.Max(nextPursuitAt,
                    matchTimeSeconds + Mathf.Max(0f, cooldownSeconds));
                ResetPlayerAggro();
            }

            public void EnterRecovery(float matchTimeSeconds, float recoverySeconds,
                float returnSeconds)
            {
                pursuitTarget = null;
                Phase = GhostActorPhase.Recovering;
                phaseUntil = matchTimeSeconds + Mathf.Max(0f, recoverySeconds);
                BeginReturn(matchTimeSeconds, Mathf.Min(recoverySeconds, returnSeconds));
                nextPursuitAt = Mathf.Max(nextPursuitAt, phaseUntil);
                ResetPlayerAggro();
            }

            private void BeginReturn(float matchTimeSeconds, float returnSeconds)
            {
                returnStartedAt = matchTimeSeconds;
                returnUntil = matchTimeSeconds + Mathf.Max(0.0001f, returnSeconds);
                returnStartOffset = replayOffset;
            }

            public void ProtectFromRetargeting(float untilMatchTime)
            {
                targetProtectedUntil = Mathf.Max(targetProtectedUntil, untilMatchTime);
            }

            public void AddBattleBonus(int halfUnits, int maximumHalfUnits)
            {
                battleBonusHalfUnits = Mathf.Min(Mathf.Max(0, maximumHalfUnits),
                    battleBonusHalfUnits + Mathf.Max(0, halfUnits));
            }

            public void Defeat(float matchTimeSeconds, float respawnSeconds)
            {
                if (!CanResolveContact) return;
                Phase = GhostActorPhase.Respawning;
                phaseUntil = matchTimeSeconds + Mathf.Max(0.01f, respawnSeconds);
                pursuitTarget = null;
                replayOffset = Vector3.zero;
                estimatedVelocity = Vector3.zero;
                ResetPlayerAggro();
                if (root != null) root.SetActive(false);
            }

            public void Dispose()
            {
                estimatedVelocity = Vector3.zero;
                if (ownsVisualRoot && root != null) UnityEngine.Object.Destroy(root);
                ownsVisualRoot = false;
            }

            private GameObject ReleaseVisualOwnership()
            {
                if (!ownsVisualRoot || root == null) return null;
                ownsVisualRoot = false;
                return root;
            }

            private void UpdateEstimatedVelocity(Vector3 previousWorldPosition, float deltaTime)
            {
                if (deltaTime <= 0.000001f)
                {
                    estimatedVelocity = Vector3.zero;
                    return;
                }

                estimatedVelocity = (root.transform.position - previousWorldPosition) / deltaTime;
                estimatedVelocity.y = 0f;
                estimatedVelocity = Vector3.ClampMagnitude(
                    estimatedVelocity,
                    MaximumTrafficPredictionSpeedMetresPerSecond);
            }

            private void StripInteractionComponents()
            {
                var colliders = root.GetComponentsInChildren<Collider>(true);
                for (var index = 0; index < colliders.Length; index++)
                {
                    colliders[index].enabled = false;
                    UnityEngine.Object.Destroy(colliders[index]);
                }
                var rigidbodies = root.GetComponentsInChildren<Rigidbody>(true);
                for (var index = 0; index < rigidbodies.Length; index++)
                {
                    rigidbodies[index].detectCollisions = false;
                    rigidbodies[index].isKinematic = true;
                    UnityEngine.Object.Destroy(rigidbodies[index]);
                }
                var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
                for (var index = 0; index < behaviours.Length; index++)
                {
                    behaviours[index].enabled = false;
                    UnityEngine.Object.Destroy(behaviours[index]);
                }
                var audioSources = root.GetComponentsInChildren<AudioSource>(true);
                for (var index = 0; index < audioSources.Length; index++)
                {
                    audioSources[index].enabled = false;
                    UnityEngine.Object.Destroy(audioSources[index]);
                }
            }

            private void CachePresentationParts()
            {
                var transforms = root.GetComponentsInChildren<Transform>(true);
                for (var index = 0; index < transforms.Length; index++)
                {
                    var item = transforms[index];
                    if (item.name.StartsWith("Progress_", StringComparison.Ordinal))
                    {
                        ProgressRingVisual.Apply(item);
                        progressSegments.Add(item.gameObject);
                    }
                    var renderer = item.GetComponent<Renderer>();
                    if (renderer == null) continue;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    if (item.name.IndexOf("Rim", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        item.name.StartsWith("Progress_", StringComparison.Ordinal))
                        tintedRenderers.Add(renderer);
                }
                progressSegments.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
                ApplyTint(normalColor);
            }

            private void BeginSpawnProtection(float matchTimeSeconds, float protectionSeconds,
                float postProtectionSeconds)
            {
                Phase = protectionSeconds > 0f
                    ? GhostActorPhase.SpawnProtected
                    : postProtectionSeconds > 0f
                        ? GhostActorPhase.Recovering
                        : GhostActorPhase.Roaming;
                phaseUntil = matchTimeSeconds + (protectionSeconds > 0f
                    ? protectionSeconds
                    : postProtectionSeconds);
                nextPursuitAt = Mathf.Max(nextPursuitAt,
                    matchTimeSeconds + protectionSeconds + postProtectionSeconds);
                targetProtectedUntil = Mathf.Max(targetProtectedUntil,
                    matchTimeSeconds + protectionSeconds);
                botPursuitsThisLife = 0;
                pursuitTarget = null;
                ResetPlayerAggro();
                if (Phase == GhostActorPhase.Recovering)
                    BeginReturn(matchTimeSeconds, postProtectionSeconds);
                root.SetActive(true);
            }

            private void ApplyRootPosition()
            {
                if (root != null) root.transform.position = replayAnchor + replayOffset;
            }

            private void UpdateTint(bool highlighted, Color pursuitTint)
            {
                if (tintInitialized && highlighted == lastHighlighted) return;
                ApplyTint(highlighted ? pursuitTint : normalColor);
                lastHighlighted = highlighted;
                tintInitialized = true;
            }

            private void ApplyTint(Color color)
            {
                propertyBlock.Clear();
                propertyBlock.SetColor(BaseColorProperty, color);
                propertyBlock.SetColor(ColorProperty, color);
                for (var index = 0; index < tintedRenderers.Count; index++)
                    tintedRenderers[index].SetPropertyBlock(propertyBlock);
            }

            private static string SanitizeName(string value)
            {
                if (string.IsNullOrWhiteSpace(value)) return "Rival";
                var builder = new StringBuilder(Mathf.Min(48, value.Length));
                for (var index = 0; index < value.Length && builder.Length < 48; index++)
                {
                    var character = value[index];
                    builder.Append(char.IsLetterOrDigit(character) || character == '-' || character == '_'
                        ? character
                        : '_');
                }
                return builder.ToString();
            }
        }
    }
}
