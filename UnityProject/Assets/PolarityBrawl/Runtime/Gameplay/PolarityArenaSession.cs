using Unity.Profiling;
using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.GhostBattle;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed partial class PolarityArenaSession : MonoBehaviour
    {
        private CargoTruck[] cargoTrucks = Array.Empty<CargoTruck>();
        public const float ProductionBaseSpeedMetresPerSecond = 6.5f;
        public const int ProductionCollectibleBodyCount = 479;
        // Kept as a compatibility alias for the acceptance harness. Production no longer
        // creates composite or scenic collectibles during Awake: all production bodies are serialized.
        public const int ProductionRuntimeCollectibleBodyCount = ProductionCollectibleBodyCount;
        public const float ProductionCaptureDownwardAcceleration = 12f;
        public const float ProductionCaptureTiltAngularAcceleration = 10f;
        public const float ProductionCaptureCommitDepth = 0.30f;
        public const float ProductionCaptureCommitTopClearance = 0.02f;
        public const float ProductionMinimumFallingSeconds = 0.06f;

        [Header("Arena")]
        [SerializeField] private Transform apertureRoot;
        [SerializeField] private Rigidbody apertureBody;
        [SerializeField] private Transform apertureVisualRoot;
        [SerializeField] private Renderer apertureRimRenderer;
        [SerializeField] private Transform controlFeedbackRoot;
        [SerializeField] private Renderer controlChevronUnderlayRenderer;
        [SerializeField] private Renderer controlChevronRenderer;
        [SerializeField] private ParticleSystem windBoostParticles;
        [SerializeField] private List<GameObject> progressSegments = new List<GameObject>();
        [SerializeField] private Material normalRimMaterial;
        [SerializeField] private Material boundaryRimMaterial;
        [SerializeField] private Collider supportCollider;
        private ApertureSurfaceStencilController stencilController;
        private MaterialPropertyBlock rimPropertyBlock;
        private Color rimTintColor;
        private bool rimTintApplied;
        private bool rimTintBoundary;
        [SerializeField] private ApertureContactModifier contactModifier;
        [SerializeField] private float supportTopY = 0.12f;
        [SerializeField] private Vector2 spawnXZ = new Vector2(0f, -12f);
        [SerializeField] private Vector2[] boundaryVertices =
        {
            new Vector2(-52f, -56f), new Vector2(52f, -56f), new Vector2(56f, -52f), new Vector2(56f, 52f),
            new Vector2(52f, 56f), new Vector2(-52f, 56f), new Vector2(-56f, 52f), new Vector2(-56f, -52f)
        };

        [Header("Movement")]
        [SerializeField] private float speedMetresPerSecond = ProductionBaseSpeedMetresPerSecond;
        [SerializeField] private float acceleration = 48f;
        [SerializeField] private float deceleration = 64f;
        [SerializeField] private float pointerFullSpeedDistance = 2.2f;
        [SerializeField] private ControlModeOverride controlModeOverride = ControlModeOverride.Automatic;

        [Header("Presentation")]
        [SerializeField] private ArenaFollowCamera followCamera;
        [SerializeField] private GameplayHudPresenter hud;
        [SerializeField] private GameplayEventAudioPlayer eventAudio;

        [Header("Saved bodies")]
        [SerializeField] private List<RuntimeCollectibleBody> collectibleBodies = new List<RuntimeCollectibleBody>();
        [SerializeField] private GrowthProfileId growthProfile = GrowthProfileId.Classic;
        [SerializeField] private bool enforceConservativeCaptureFit;
        [SerializeField, Min(1)] private int expectedSavedBodyCount = ProductionCollectibleBodyCount;

        private readonly ScoreLedger scoreLedger = new ScoreLedger();
        private readonly TurboReserve turboReserve = new TurboReserve();
        private readonly HashSet<RuntimeCollectibleBody> apertureFitConfirmedBodies =
            new HashSet<RuntimeCollectibleBody>();
        // Once a fitting body has physically entered the opening, moving the hole must
        // not recreate a floor through it. Keep that support released until pool/reset.
        private readonly HashSet<RuntimeCollectibleBody> releasedCaptureBodies =
            new HashSet<RuntimeCollectibleBody>();
        private readonly List<RuntimeCollectibleBody> releasedCaptureScratch =
            new List<RuntimeCollectibleBody>();
        private readonly Dictionary<SpatialCell, List<RuntimeCollectibleBody>> groundedBodiesByCell =
            new Dictionary<SpatialCell, List<RuntimeCollectibleBody>>();
        private readonly Dictionary<RuntimeCollectibleBody, SpatialCell> bodySpatialCells =
            new Dictionary<RuntimeCollectibleBody, SpatialCell>();
        private readonly HashSet<RuntimeCollectibleBody> activeLifecycleBodies =
            new HashSet<RuntimeCollectibleBody>();
        private readonly List<RuntimeCollectibleBody> lifecycleCandidateScratch =
            new List<RuntimeCollectibleBody>(ProductionCollectibleBodyCount);
        private MaterialPropertyBlock chevronPropertyBlock;
        private ConvexArenaBoundary boundary;
        private Vector2 moveIntent;
        private Vector2 currentVelocity;
        private Vector2 lastDirection = Vector2.up;
        private float visualDiameter = GrowthCurve.DiameterForLevel(1);
        private float tweenStartDiameter = GrowthCurve.DiameterForLevel(1);
        private float tweenTargetDiameter = GrowthCurve.DiameterForLevel(1);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private int debugSizeLevel;
        public int DebugSizeLevel => debugSizeLevel > 0 ? debugSizeLevel : GrowthCurve.LevelFor(ScoreHalfUnits, growthProfile);

        public void AdjustDebugSize(int direction)
        {
            if (!GameplaySimulationActive || direction == 0) return;
            debugSizeLevel = Mathf.Clamp(DebugSizeLevel + Math.Sign(direction), 1,
                GrowthCurve.ThresholdHalfUnitsFor(growthProfile).Count);
            BeginGrowthTweenForCurrentScore();
        }
#endif
        private float tweenElapsed;
        private float boundaryFeedbackUntil;
        private int scoreEventCount;
        private int snapshotRevision;
        private int lastPublishedFrame = -1;
        private bool moveIntentOverrideEnabled;
        private Vector2 moveIntentOverride;
        private ArenaMicroScene[] microScenes;
        private bool platformSuspended;
        private bool tutorialBlocked;
        private bool localPlayerDowned;
        private bool usingMobileControls;
        private bool desktopBoostHeld;
        private bool desktopBoostRequested;
        private bool turboRequestOverrideEnabled;
        private bool turboRequestOverride;
        private float feedbackYawVelocity;
        private float nextRenderCullingUpdate;
        private RuntimeMaterialCanonicalizer.Result materialOptimization;
        private float maximumPlacementClearanceRadius;
        private LivingTrafficCoordinator livingTrafficCoordinator;
        private GhostBattleFlowController ghostBattleFlow;
        private readonly LivingTrafficThreatSnapshot[] livingTrafficThreatScratch =
            new LivingTrafficThreatSnapshot[GhostBattleFlowController.ArenaParticipantLimit];
        private readonly List<RuntimeCollectibleBody> minimumCaptureSupportScratch = new List<RuntimeCollectibleBody>();
        private readonly List<RuntimeCollectibleBody> aperturePassageScratch = new List<RuntimeCollectibleBody>();
        private readonly List<RuntimeCollectibleBody> apertureEntryBlockedScratch = new();
        private readonly List<ApertureContactModifier.SurfaceSupport> surfaceSupportScratch = new();
        private readonly List<RuntimeCollectibleBody> livingTrafficCaptureProtectionScratch =
            new List<RuntimeCollectibleBody>(42);

        private const float CollectibleSpatialCellSize = 8f;

        private static readonly int BaseColorProperty = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorProperty = Shader.PropertyToID("_Color");
        private static readonly Color ChevronUnderlayColor = new Color32(68, 72, 74, 255);
        private static readonly Color ChevronGrayColor = new Color32(112, 118, 120, 255);

        public event Action<GameplaySnapshot> SnapshotChanged;
        public event Action<RuntimeCollectibleBody, int> ScoreCommitted;
        public event Action SessionRestarted;
        public event Action<ArenaPresentationState> PresentationStateChanged;

        public ArenaPresentationState PresentationState { get; private set; } = ArenaPresentationState.Playing;
        /// <summary>Last tint written to the aperture rim property block; default until applied.</summary>
        internal Color AppliedRimTint => rimTintColor;
        internal bool RimTintApplied => rimTintApplied;
        public GameplaySnapshot Snapshot { get; private set; } = new GameplaySnapshot(0, GrowthCurve.DiameterForLevel(1), GrowthCurve.DiameterForLevel(1));
        public IReadOnlyList<RuntimeCollectibleBody> CollectibleBodies => collectibleBodies;
        public SourceCampaign.SourceCampaignSceneSession ActiveSourceCampaign { get; private set; }
        public GrowthProfileId GrowthProfile => growthProfile;
        public int ExpectedSavedBodyCount => TryGetComponent<Workshop.WorkshopMapContract>(out var workshopMap)
            ? workshopMap.expectedBodyCount : growthProfile == GrowthProfileId.Classic
            ? ProductionCollectibleBodyCount
            : expectedSavedBodyCount;
        public IReadOnlyList<ArenaMicroScene> MicroScenes => microScenes;
        public int ScoreEventCount => scoreEventCount;
        public int SuccessfulScoreCommitCount => scoreLedger.UniqueCommitCount;
        public int RetainedScoreIdentityCount => scoreLedger.RetainedIdentityCount;
        public int SnapshotRevision => snapshotRevision;
        public int LastPublishedFrame => lastPublishedFrame;
        public int SnapshotSubscriberCount => SnapshotChanged?.GetInvocationList().Length ?? 0;
        public int ScoreSubscriberCount => ScoreCommitted?.GetInvocationList().Length ?? 0;
        public Vector2 MoveIntent => moveIntent;
        public float VisualDiameter => visualDiameter;
        public float CaptureDiameter => visualDiameter;
        public float VisibleOpeningDiameter => PhysicalApertureRadius * 2f;
        public float VisibleBowlDepth => ApertureVisualContract.DepthForOpening(VisibleOpeningDiameter);
        public bool BoostActive => GameplaySimulationActive && turboReserve.IsActive;
        public float BoostRemainingSeconds => turboReserve.RemainingSeconds;
        public Camera GameplayCamera => followCamera != null ? followCamera.GameplayCamera : null;
        public float TurboCharge01 => turboReserve.Normalized;
        public TurboReservePhase TurboPhase => turboReserve.Phase;
        public bool TurboExhausted => turboReserve.IsExhausted;
        public float CurrentSpeedMultiplier => BoostActive ? TurboReserve.SpeedMultiplier : 1f;
        public float BaseSpeedMetresPerSecond => speedMetresPerSecond;
        public float CurrentSpeedMetresPerSecond => speedMetresPerSecond * CurrentSpeedMultiplier;
        public bool UsingMobileControls => usingMobileControls;
        public bool PlatformSuspended => platformSuspended;
        public bool LocalPlayerDowned => localPlayerDowned;
        public bool GameplaySimulationActive =>
            PresentationState == ArenaPresentationState.Playing && !platformSuspended && !tutorialBlocked;
        public bool TutorialBlocked => tutorialBlocked;
        public RuntimeMaterialCanonicalizer.Result MaterialOptimization => materialOptimization;
        public LivingTrafficCoordinator LivingTrafficCoordinator => livingTrafficCoordinator;
        public Transform ControlFeedbackRoot => controlFeedbackRoot;
        public ParticleSystem WindBoostParticles => windBoostParticles;
        public Transform ApertureVisualRoot => apertureVisualRoot;
        public Vector3 AperturePosition => apertureBody.position;
        public Vector2 SpawnXZ => spawnXZ;
        public int ScoreHalfUnits => scoreLedger.ScoreHalfUnits;
        public int ActiveBodyCount => collectibleBodies.Count(body => body != null && body.gameObject.activeSelf);
        public int PooledBodyCount => collectibleBodies.Count(body => body != null && body.State == CaptureLifecycleState.Pooled);
        public int ActiveGrowthTweenCount => Mathf.Abs(visualDiameter - tweenTargetDiameter) > 0.0001f ? 1 : 0;
        // The saved session uses Update/FixedUpdate state machines and deliberately owns no coroutines.
        public int ActiveSessionCoroutineCount => 0;
        public const string P0GhostActorPhysicsPolicy = "ColliderlessKinematicDefaultLayer";
        public bool UsesP0GhostActorPhysicsPolicy =>
            apertureRoot != null &&
            apertureBody != null &&
            apertureBody.gameObject == apertureRoot.gameObject &&
            apertureBody.isKinematic &&
            !apertureBody.useGravity &&
            apertureRoot.gameObject.layer == LayerMask.NameToLayer("Default") &&
            apertureRoot.GetComponentsInChildren<Rigidbody>(true).Length == 1 &&
            apertureRoot.GetComponentsInChildren<Collider>(true).Length == 0;

        private float PhysicalApertureRadius =>
            ApertureVisualContract.OuterRadius * (visualDiameter / GrowthCurve.BaseDiameter);

        private void Awake()
        {
            chevronPropertyBlock = new MaterialPropertyBlock();
            BuildBoundaryContract();
            DiscoverMicroScenes();
            DiscoverLivingTraffic();
            cargoTrucks = gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<CargoTruck>(true)).ToArray();
            foreach (var truck in cargoTrucks) truck.ValidateOrThrow();
            // Unity does not guarantee Awake ordering between the saved session and HUD. Apply the
            // current viewport metrics before validating the saved responsive targets so a session
            // cannot abort when the session happens to wake before GameplayHudPresenter.
            hud.ApplyResponsiveMetrics(Screen.width, Screen.height);
            Canvas.ForceUpdateCanvases();
            ValidateOrThrow();
            stencilController = apertureRoot.GetComponent<ApertureSurfaceStencilController>();
            stencilController.Bind(supportCollider, microScenes);
            if (stencilController.BoundRendererCount == 0)
                throw new InvalidOperationException("RC aperture stencil did not bind any saved arena surface renderer.");
            foreach (var collectibleBody in collectibleBodies) collectibleBody.InitializeIfNeeded();
            foreach (var truck in cargoTrucks) truck.ResetLoad(this);
            livingTrafficCoordinator.InitializeIfNeeded();
            RebuildCollectibleSpatialIndex();
            materialOptimization = RuntimeMaterialCanonicalizer.Canonicalize(collectibleBodies);
            gameObject.AddComponent<BuildingOcclusionFade>().Bind(this);
            contactModifier.SetPhysicalApertureBodies(collectibleBodies);
            RefreshLivingTrafficCaptureProtection();
            contactModifier.SetContactCircle(apertureBody.position, PhysicalApertureRadius);
            Physics.SyncTransforms();
            for (var i = 0; i < microScenes.Length; i++)
                microScenes[i].InitializeReplenishment(supportCollider, collectibleBodies);
            hud.Bind(this);
            hud.SetState(ArenaPresentationState.Playing);
            RefreshControlProfile(true);
            ApplyAperturePresentation(true);
            PublishSnapshot();
            PlayerProfileService.Changed += OnProfileChanged;
        }

        private void OnProfileChanged(PlayerProfile profile)
        {
            // A disabled session stops updating but still renders behind Home; keep the rim tint
            // aligned with a freshly selected appearance without running the full presentation.
            if (apertureRimRenderer == null) return;
            ApplyAppearanceRimTint(Time.unscaledTime < boundaryFeedbackUntil);
        }

        private void OnDestroy()
        {
            PlayerProfileService.Changed -= OnProfileChanged;
            apertureFitConfirmedBodies.Clear();
            releasedCaptureBodies.Clear();
            releasedCaptureScratch.Clear();
            minimumCaptureSupportScratch.Clear();
            groundedBodiesByCell.Clear();
            bodySpatialCells.Clear();
            activeLifecycleBodies.Clear();
            lifecycleCandidateScratch.Clear();
            livingTrafficCaptureProtectionScratch.Clear();
            ResetTransientControls(false);
            if (Time.timeScale == 0f) Time.timeScale = 1f;
        }

        private void Update()
        {
            if (tutorialBlocked) return;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.P) ||
                Input.GetButtonDown("Cancel"))
            {
                if (PresentationState == ArenaPresentationState.Playing) Pause();
                else if (!hud.TryHandlePauseBack()) Resume();
            }
            if (Input.GetKeyDown(KeyCode.F2)) ShowResultForReview();

            RefreshControlProfile(false);
            desktopBoostHeld = false;
            desktopBoostRequested = false;
            moveIntent = GameplaySimulationActive && !localPlayerDowned ? ReadMoveIntent() : Vector2.zero;
            if (GameplaySimulationActive && usingMobileControls)
                hud.MobileControls.AdvanceBoostGesture(Time.unscaledDeltaTime);
            var mobileBoostRequested = usingMobileControls && hud.MobileControls != null &&
                                       hud.MobileControls.BoostRequested;
            var inputHeld = usingMobileControls ? mobileBoostRequested : desktopBoostHeld;
            var inputRequest = usingMobileControls ? mobileBoostRequested : desktopBoostRequested;
            var boostPhysicallyHeld = turboRequestOverrideEnabled ? turboRequestOverride : inputHeld;
            var boostRequested = turboRequestOverrideEnabled ? turboRequestOverride : inputRequest;
            var hasMoveIntent = moveIntent.sqrMagnitude >=
                                MoveIntentMath.DefaultDeadZone * MoveIntentMath.DefaultDeadZone;
            turboReserve.Tick(Time.unscaledDeltaTime, boostPhysicallyHeld, boostRequested && hasMoveIntent,
                GameplaySimulationActive && !localPlayerDowned);
            ApplyTurboPresentation();
            if (moveIntent.sqrMagnitude >= MoveIntentMath.DefaultDeadZone * MoveIntentMath.DefaultDeadZone)
                lastDirection = moveIntent.normalized;

            UpdateGrowthTween();
            for (var i = 0; i < microScenes.Length; i++) microScenes[i].TickReplenishmentVisual(Time.time);
            RefreshCollectibleRenderCulling();
            ApplyAperturePresentation(false);
            UpdateWindBoostPresentation();
            PublishSnapshot();
        }

        private void FixedUpdate()
        {
            if (!GameplaySimulationActive) return;
#if UNITY_EDITOR
            WorkshopFixedTickCount++;
#endif
            var fixedUpdateStarted = PerformanceAuditTelemetry.Timestamp();
            var desiredVelocity = moveIntent * CurrentSpeedMetresPerSecond;
            var rate = moveIntent.sqrMagnitude > 0f ? acceleration : deceleration;
            currentVelocity = Vector2.MoveTowards(currentVelocity, desiredVelocity, rate * Time.fixedDeltaTime);

            var position = new Float2(apertureBody.position.x, apertureBody.position.z);
            var velocity = new Float2(currentVelocity.x, currentVelocity.y);
            // The boundary constrains the full visible bowl, not only its centre. This prevents the water
            // from clipping half of the aperture at every progression level.
            var boundaryInset = (growthProfile == GrowthProfileId.SourceCampaign
                ? PhysicalApertureRadius : visualDiameter * 0.5f) + 0.08f;
            var result = boundary.ResolveMotion(position, velocity, Time.fixedDeltaTime, boundaryInset);
            currentVelocity = new Vector2(result.Velocity.X, result.Velocity.Y);
            var nextPosition = new Vector3(result.Position.X, apertureBody.position.y, result.Position.Y);
            apertureBody.MovePosition(nextPosition);
            contactModifier.SetContactCircle(nextPosition, PhysicalApertureRadius);
            if (result.TouchedBoundary) boundaryFeedbackUntil = Time.unscaledTime + 0.18f;

            // Capture observes positions from the completed physics step before any
            // locomotion owner queues forces for the next one. Refresh its moving
            // broad phase here so reversing the call order cannot leave stale cells.
            if (livingTrafficCoordinator != null && !RefreshAndValidateLivingTrafficSpatialCells())
                throw new InvalidOperationException("Living-traffic capture cells are stale before lifecycle evaluation.");

            var lifecycleStarted = PerformanceAuditTelemetry.Timestamp();
            // Carried fruit cannot enter capture. Released fruit moves faster than the
            // ordinary 4 Hz culling scan, so keep its small finite roster current here.
            foreach (var truck in cargoTrucks)
            {
                truck.TickFixed();
                foreach (var fruit in truck.Cargo) RefreshGroundedSpatialCell(fruit);
            }
            EvaluateCollectibleLifecycle(nextPosition, result.TouchedBoundary,
                out var lifecycleCandidates,
                out var lifecycleBoundsQueries,
                out var lifecycleFitQueries,
                out var lifecycleOverlaps);
            var lifecycleFinished = PerformanceAuditTelemetry.Timestamp();
            TickLivingTraffic(nextPosition);
            for (var i = 0; i < microScenes.Length; i++)
                microScenes[i].TickReplenishmentFixed(Time.fixedTime, nextPosition, visualDiameter * 0.5f);
            RefreshLivingTrafficCaptureProtection();
            PerformanceAuditTelemetry.RecordFixedUpdate(
                fixedUpdateStarted,
                lifecycleStarted,
                lifecycleFinished,
                lifecycleCandidates,
                lifecycleBoundsQueries,
                lifecycleFitQueries,
                lifecycleOverlaps);
        }

        public void Configure(
            Transform actorRoot,
            Rigidbody actorBody,
            Transform visualRoot,
            Renderer rim,
            Transform feedbackRoot,
            Renderer chevronUnderlay,
            Renderer chevron,
            ParticleSystem boostParticles,
            List<GameObject> mintProgressSegments,
            Material rimMaterial,
            Material edgeMaterial,
            Collider floorSupport,
            ApertureContactModifier modifier,
            ArenaFollowCamera cameraFollow,
            GameplayHudPresenter hudPresenter,
            List<RuntimeCollectibleBody> bodies)
        {
            apertureRoot = actorRoot;
            apertureBody = actorBody;
            apertureVisualRoot = visualRoot;
            apertureRimRenderer = rim;
            controlFeedbackRoot = feedbackRoot;
            controlChevronUnderlayRenderer = chevronUnderlay;
            controlChevronRenderer = chevron;
            windBoostParticles = boostParticles;
            progressSegments = mintProgressSegments;
            normalRimMaterial = rimMaterial;
            boundaryRimMaterial = edgeMaterial;
            supportCollider = floorSupport;
            contactModifier = modifier;
            followCamera = cameraFollow;
            hud = hudPresenter;
            collectibleBodies = bodies;
        }

        /// <summary>Author the complete City roster before play; Classic Configure retains its defaults.</summary>
        public void ConfigureCityGameplay(int expectedCount, List<RuntimeCollectibleBody> bodies)
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("City gameplay must be configured in the saved scene before play.");
            if (expectedCount <= 0) throw new ArgumentOutOfRangeException(nameof(expectedCount));
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));
            if (bodies.Count != expectedCount)
                throw new ArgumentException("City body count differs from its complete saved roster.", nameof(bodies));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var savedBody in bodies)
            {
                if (savedBody == null || string.IsNullOrWhiteSpace(savedBody.StableInstanceId))
                    throw new ArgumentException("City roster contains a missing body or stable id.", nameof(bodies));
                if (!ids.Add(savedBody.StableInstanceId))
                    throw new ArgumentException("City roster contains a duplicate stable id: " +
                                                savedBody.StableInstanceId, nameof(bodies));
            }
            collectibleBodies = new List<RuntimeCollectibleBody>(bodies);
            expectedSavedBodyCount = expectedCount;
            growthProfile = GrowthProfileId.City;
        }

        public void ConfigureGrandDistrictsGameplay(List<RuntimeCollectibleBody> bodies)
        {
            ConfigureCityGameplay(bodies?.Count ?? 0, bodies);
            growthProfile = GrowthProfileId.GrandDistricts;
        }

        public void ConfigureSourceCampaignGameplay(List<RuntimeCollectibleBody> bodies, Vector3 spawn)
        {
            ConfigureCityGameplay(bodies?.Count ?? 0, bodies);
            growthProfile = GrowthProfileId.SourceCampaign;
            spawnXZ = new Vector2(spawn.x, spawn.z);
        }

        /// <summary>Register saved additive content while the original Downtown is still at Home.</summary>
        public void RegisterSourceCampaignContent(SourceCampaign.SourceCampaignSceneSession source,
            IReadOnlyList<RuntimeCollectibleBody> additions, IReadOnlyList<ArenaMicroScene> addedGroups)
        {
            if (!Application.isPlaying || enabled || ActiveSourceCampaign != null || source == null ||
                gameObject.scene.path != CityMaps.CityMapSceneCatalog.DowntownScenePath)
                throw new InvalidOperationException("Source content requires an idle native Downtown session.");
            if (additions == null || addedGroups == null || additions.Count == 0 || addedGroups.Count == 0)
                throw new InvalidOperationException("Source content has no saved physical roster.");
            var ids = new HashSet<string>(collectibleBodies.Select(b => b.StableInstanceId), StringComparer.Ordinal);
            foreach (var body in additions)
            {
                if (body == null || !ids.Add(body.StableInstanceId))
                    throw new InvalidOperationException("Source content has a missing or duplicate body.");
                body.ValidateOrThrow();
            }
            ActiveSourceCampaign = source;
            collectibleBodies.AddRange(additions);
            expectedSavedBodyCount = collectibleBodies.Count;
            growthProfile = GrowthProfileId.SourceCampaign;
            microScenes = microScenes.Concat(addedGroups).ToArray();
            source.BindRuntime(this);
            foreach (var body in additions) body.InitializeIfNeeded();
            foreach (var group in addedGroups) group.InitializeReplenishment(supportCollider, collectibleBodies);
            stencilController.Bind(supportCollider, microScenes);
            contactModifier.SetPhysicalApertureBodies(collectibleBodies);
            RebuildCollectibleSpatialIndex();
            var bindings = gameObject.scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            bindings.collectibleBodies = new List<RuntimeCollectibleBody>(collectibleBodies);
            bindings.scenicClusters.AddRange(addedGroups.Select(g => g.transform));
            Physics.SyncTransforms();
            bindings.ValidateOrThrow();
        }

        public void Pause()
        {
            if (PresentationState != ArenaPresentationState.Playing) return;
            PresentationState = ArenaPresentationState.Paused;
            ResetTransientControls();
            ApplySimulationTimeScale();
            hud.SetState(PresentationState);
            PresentationStateChanged?.Invoke(PresentationState);
        }

        public void Resume()
        {
            if (PresentationState == ArenaPresentationState.Playing) return;
            ResetTransientControls();
            eventAudio.StopDefeat();
            PresentationState = ArenaPresentationState.Playing;
            ApplySimulationTimeScale();
            hud.SetState(PresentationState);
            PresentationStateChanged?.Invoke(PresentationState);
        }

        public void ShowResultForReview()
        {
            EndExternalMatch(true);
        }

        public void EndExternalMatch(bool playerDefeated)
        {
            var enteringResult = PresentationState != ArenaPresentationState.Result;
            PresentationState = ArenaPresentationState.Result;
            ResetTransientControls();
            ApplySimulationTimeScale();
            hud.SetState(PresentationState);
            hud.ApplySnapshot(Snapshot, snapshotRevision, lastPublishedFrame);
            PresentationStateChanged?.Invoke(PresentationState);
            if (!enteringResult) return;
            if (playerDefeated) eventAudio.PlayDefeat();
            else eventAudio.StopDefeat();
        }

        /// <summary>
        /// Downed = local input/capture/contact disabled while the match continues. Owned by the
        /// match-rules lifecycle; the session only applies the physical/presentation side effects.
        /// </summary>
        public void SetLocalPlayerDowned(bool downed)
        {
            if (localPlayerDowned == downed) return;
            localPlayerDowned = downed;
            if (downed)
            {
                moveIntent = Vector2.zero;
                currentVelocity = Vector2.zero;
                ResetTransientControls();
                contactModifier.SetContactCircle(apertureBody.position, 0f);
                if (windBoostParticles != null && windBoostParticles.isPlaying)
                    windBoostParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            else
            {
                contactModifier.SetContactCircle(apertureBody.position, PhysicalApertureRadius);
            }
            if (apertureVisualRoot != null) apertureVisualRoot.gameObject.SetActive(!downed);
            if (controlFeedbackRoot != null) controlFeedbackRoot.gameObject.SetActive(!downed);
        }

        /// <summary>
        /// Respawns the local player at the authoritative spawn after a committed defeat. Score,
        /// growth and the captured-object ledger are deliberately untouched.
        /// </summary>
        public void RespawnLocalPlayer()
        {
            var spawn = new Vector3(spawnXZ.x, supportTopY + 0.018f, spawnXZ.y);
            apertureRoot.SetPositionAndRotation(spawn, Quaternion.identity);
            apertureBody.position = spawn;
            apertureBody.rotation = Quaternion.identity;
            if (!apertureBody.isKinematic)
            {
                apertureBody.linearVelocity = Vector3.zero;
                apertureBody.angularVelocity = Vector3.zero;
            }
            currentVelocity = Vector2.zero;
            moveIntent = Vector2.zero;
            lastDirection = Vector2.up;
            feedbackYawVelocity = 0f;
            ResetTransientControls();
            SetLocalPlayerDowned(false);
            contactModifier.SetContactCircle(spawn, PhysicalApertureRadius);
            followCamera.Snap();
        }

        public void RestartSession()
        {
            eventAudio.ResetSession();
            localPlayerDowned = false;
            if (apertureVisualRoot != null) apertureVisualRoot.gameObject.SetActive(true);
            if (controlFeedbackRoot != null) controlFeedbackRoot.gameObject.SetActive(true);
            captureOwners.Clear();
            capturedGenerations.Clear();
            opponentContactCircles.Clear();
            contactModifier.SetOpponentCircles(opponentContactCircles);
            apertureFitConfirmedBodies.Clear();
            releasedCaptureBodies.Clear();
            releasedCaptureScratch.Clear();
            minimumCaptureSupportScratch.Clear();
            aperturePassageScratch.Clear();
            apertureEntryBlockedScratch.Clear();
            surfaceSupportScratch.Clear();
            scoreLedger.Restart();
            scoreEventCount = 0;
            ResetTransientControls();
            turboReserve.ResetFull();
            turboRequestOverrideEnabled = false;
            turboRequestOverride = false;
            moveIntentOverrideEnabled = false;
            moveIntentOverride = Vector2.zero;
            lastDirection = Vector2.up;
            feedbackYawVelocity = 0f;
            visualDiameter = GrowthCurve.DiameterForLevel(1, growthProfile);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            debugSizeLevel = 0;
#endif
            SessionRestarted?.Invoke();
            tweenStartDiameter = visualDiameter;
            tweenTargetDiameter = visualDiameter;
            tweenElapsed = GrowthCurve.TweenDuration;
            var spawn = new Vector3(spawnXZ.x, supportTopY + 0.018f, spawnXZ.y);
            apertureRoot.SetPositionAndRotation(spawn, Quaternion.identity);
            apertureBody.position = spawn;
            apertureBody.rotation = Quaternion.identity;
            foreach (var collectibleBody in collectibleBodies) collectibleBody.ResetToSpawn(Time.fixedTime);
            livingTrafficCoordinator?.ResetAllRuntimeState();
            foreach (var truck in cargoTrucks) truck.ResetLoad(this);
            RefreshLivingTrafficCaptureProtection();
            RebuildCollectibleSpatialIndex();
            for (var i = 0; i < microScenes.Length; i++) microScenes[i].ResetReplenishment(Time.fixedTime);
            if (growthProfile == GrowthProfileId.GrandDistricts)
                GetComponent<PolarityBrawl.Runtime.CityMaps.GrandDistrictsRecovery>()?.ResetQueue();
            contactModifier.ResetDiagnostics();
            contactModifier.SetPhysicalApertureBodies(collectibleBodies);
            contactModifier.SetContactCircle(spawn, PhysicalApertureRadius);
            PresentationState = ArenaPresentationState.Playing;
            ApplySimulationTimeScale();
            hud.SetState(PresentationState);
            PresentationStateChanged?.Invoke(PresentationState);
            ApplyTurboPresentation();
            followCamera.Snap();
            ApplyAperturePresentation(true);
            PublishSnapshot();
        }

        /// <summary>
        /// Applies a confirmed stronger-start receipt to a run that already exists and is
        /// running. The consume is durable provider-side (consumedBy=runId); the local ledger
        /// identity "rewarded-start" makes any second call for the same run a no-op.
        /// </summary>
        public bool TryApplyRewardedSoloStart(string runId)
        {
            if (PresentationState != ArenaPresentationState.Playing || ScoreHalfUnits != 0 ||
                scoreLedger.UniqueCommitCount != 0 || PublicationServices.Instance == null ||
                !PlayerProfileModel.ValidId(runId)) return false;
            if (!PublicationServices.Instance.TryConsumeStrongerStart(runId)) return false;
            var bonus = GrowthCurve.ThresholdHalfUnitsFor(growthProfile)[1];
            if (!scoreLedger.TryCommit("rewarded-start", 0, bonus)) return false;
            visualDiameter = GrowthCurve.DiameterForLevel(2, growthProfile);
            tweenStartDiameter = visualDiameter;
            tweenTargetDiameter = visualDiameter;
            tweenElapsed = GrowthCurve.TweenDuration;
            ApplyAperturePresentation(true);
            followCamera.Snap();
            PublishSnapshot();
            return true;
        }

        public bool TryCommitGhostDefeat(string ghostStableId, int rewardHalfUnits)
        {
            if (string.IsNullOrWhiteSpace(ghostStableId))
                throw new ArgumentException("Ghost stable id is required.", nameof(ghostStableId));
            if (rewardHalfUnits <= 0)
                throw new ArgumentOutOfRangeException(nameof(rewardHalfUnits));

            var ledgerId = "ghost-battle-" + ghostStableId.Trim();
            if (!scoreLedger.TryCommit(ledgerId, 0, rewardHalfUnits)) return false;

            scoreEventCount++;
            eventAudio.PlayRivalElimination();
            BeginGrowthTweenForCurrentScore();
            PublishSnapshot();
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void SetMoveIntentOverride(Vector2 requestedIntent)
        {
            moveIntentOverride = NormalizeIntent(requestedIntent);
            moveIntentOverrideEnabled = true;
            if (GameplaySimulationActive) moveIntent = moveIntentOverride;
        }

        public void ClearMoveIntentOverride()
        {
            moveIntentOverrideEnabled = false;
            moveIntentOverride = Vector2.zero;
            moveIntent = Vector2.zero;
        }

        public void SetControlModeOverrideForValidation(ControlModeOverride requestedMode)
        {
            controlModeOverride = requestedMode;
            ResetTransientControls();
            turboReserve.ResetFull();
            turboRequestOverrideEnabled = false;
            turboRequestOverride = false;
            RefreshControlProfile(true);
            ApplyTurboPresentation();
        }

        public void SetTurboRequestForValidation(bool requested)
        {
            turboRequestOverrideEnabled = true;
            turboRequestOverride = requested;
            var hasMoveIntent = moveIntent.sqrMagnitude >=
                                MoveIntentMath.DefaultDeadZone * MoveIntentMath.DefaultDeadZone;
            turboReserve.Tick(0f, requested, requested && hasMoveIntent,
                GameplaySimulationActive);
            ApplyTurboPresentation();
        }

        public void ClearTurboRequestOverrideForValidation()
        {
            turboRequestOverrideEnabled = false;
            turboRequestOverride = false;
            turboReserve.Tick(0f, false, false, GameplaySimulationActive);
            ApplyTurboPresentation();
        }

        public void AdvanceTurboForValidation(float unscaledDeltaTime)
        {
            var hasMoveIntent = moveIntent.sqrMagnitude >=
                                MoveIntentMath.DefaultDeadZone * MoveIntentMath.DefaultDeadZone;
            turboReserve.Tick(unscaledDeltaTime, turboRequestOverride, turboRequestOverride && hasMoveIntent,
                GameplaySimulationActive);
            ApplyTurboPresentation();
        }

        public void ResetTurboForValidation()
        {
            turboReserve.ResetFull();
            turboRequestOverrideEnabled = false;
            turboRequestOverride = false;
            ApplyTurboPresentation();
        }

        public void SetAperturePositionForValidation(Vector2 requestedXZ)
        {
            if (boundary == null) BuildBoundaryContract();
            var clamped = boundary.Clamp(new Float2(requestedXZ.x, requestedXZ.y));
            var position = new Vector3(clamped.X, supportTopY + 0.018f, clamped.Y);
            apertureRoot.SetPositionAndRotation(position, Quaternion.identity);
            apertureBody.position = position;
            apertureBody.rotation = Quaternion.identity;
            currentVelocity = Vector2.zero;
            contactModifier.SetContactCircle(position, PhysicalApertureRadius);
            Physics.SyncTransforms();
            followCamera.Snap();
        }

        public float SignedBoundaryDistanceForValidation
        {
            get
            {
                if (boundary == null) BuildBoundaryContract();
                return boundary.SignedDistance(new Float2(apertureBody.position.x, apertureBody.position.z));
            }
        }

        public float SavedVisualDiameterForValidation => GrowthCurve.BaseDiameter * apertureVisualRoot.localScale.x;
        public float CommitEligibilityDiameterForValidation => visualDiameter;
#endif

        public bool ContainsAperturePosition(float tolerance = 0.001f)
        {
            if (boundary == null) BuildBoundaryContract();
            return boundary.Contains(new Float2(apertureBody.position.x, apertureBody.position.z), tolerance);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void SetApertureDiameterForValidation(float diameter)
        {
            if (diameter <= 0f || float.IsNaN(diameter) || float.IsInfinity(diameter))
                throw new ArgumentOutOfRangeException(nameof(diameter));
            visualDiameter = diameter;
            tweenStartDiameter = diameter;
            tweenTargetDiameter = diameter;
            tweenElapsed = GrowthCurve.TweenDuration;
            contactModifier.SetPhysicalApertureBodies(collectibleBodies);
            contactModifier.SetContactCircle(apertureBody.position, PhysicalApertureRadius);
            ApplyAperturePresentation(true);
            PublishSnapshot();
        }
#endif

        public void ValidateOrThrow()
        {
            if (!UsesP0GhostActorPhysicsPolicy)
                throw new InvalidOperationException(
                    $"RC aperture must use P0 ghost actor policy '{P0GhostActorPhysicsPolicy}': one gravity-free kinematic root Rigidbody, Default layer, and no Collider in its hierarchy.");
            if (apertureVisualRoot == null || apertureRimRenderer == null || controlFeedbackRoot == null ||
                controlChevronUnderlayRenderer == null || controlChevronRenderer == null || windBoostParticles == null)
                throw new InvalidOperationException("RC aperture presentation references are incomplete.");
            if (controlFeedbackRoot.parent != apertureRoot || controlFeedbackRoot == apertureVisualRoot ||
                Vector3.Distance(controlFeedbackRoot.localScale, Vector3.one) > 0.0001f)
                throw new InvalidOperationException("ControlFeedbackRoot must be a saved, non-scaled sibling of aperture Visual.");
            if (apertureVisualRoot.parent != apertureRoot ||
                Mathf.Abs(apertureVisualRoot.localPosition.y - ApertureVisualContract.VisualSurfaceOffsetY) > 0.0001f)
                throw new InvalidOperationException("Aperture Visual must stay anchored to the arena support plane.");
            var stencilController = apertureRoot.GetComponent<ApertureSurfaceStencilController>();
            if (stencilController == null || !stencilController.HasCompleteSavedConfiguration)
                throw new InvalidOperationException(
                    "RC aperture requires a complete saved surface stencil material configuration.");
            if (apertureRoot.GetComponentsInChildren<Renderer>(true).Any(renderer => renderer.name == "MoveIntentArc_25deg"))
                throw new InvalidOperationException("Legacy MoveIntentArc_25deg must not remain in the saved aperture.");
            if (windBoostParticles.main.simulationSpace != ParticleSystemSimulationSpace.World ||
                windBoostParticles.main.maxParticles != 20 || windBoostParticles.trails.enabled ||
                windBoostParticles.collision.enabled)
                throw new InvalidOperationException("Saved boost wind particle contract drifted.");
            if (normalRimMaterial == null || boundaryRimMaterial == null || progressSegments == null || progressSegments.Count != 24)
                throw new InvalidOperationException("RC aperture requires shared rim materials and exactly 24 saved progress segments.");
            if (supportCollider == null || contactModifier == null || contactModifier.SupportCollider != supportCollider)
                throw new InvalidOperationException("RC support/contact modifier references are incomplete.");
            if (!Mathf.Approximately(speedMetresPerSecond, ProductionBaseSpeedMetresPerSecond))
                throw new InvalidOperationException(
                    "RC base movement speed must remain score/level independent; turbo is the only speed multiplier.");
            if (followCamera == null || hud == null || eventAudio == null)
                throw new InvalidOperationException("RC camera/HUD/gameplay event audio references are incomplete.");
            if (hud.MobileControls == null)
                throw new InvalidOperationException("RC session requires the saved HUD mobile controls binding.");
            if (growthProfile != GrowthProfileId.Classic && growthProfile != GrowthProfileId.City &&
                growthProfile != GrowthProfileId.GrandDistricts && growthProfile != GrowthProfileId.SourceCampaign)
                throw new InvalidOperationException("The saved arena has an unknown growth profile.");
            var expectedBodyCount = ExpectedSavedBodyCount;
            var workshopMap = GetComponent<Workshop.WorkshopMapContract>();
            if (workshopMap != null) workshopMap.Validate(collectibleBodies);
            if (expectedBodyCount < 0 || expectedBodyCount == 0 && workshopMap == null)
                throw new InvalidOperationException("The saved arena body count must be positive.");
            if (collectibleBodies == null || collectibleBodies.Count != expectedBodyCount)
                throw new InvalidOperationException(
                    $"RC requires exactly {expectedBodyCount} dynamic bodies in this context; found {collectibleBodies?.Count ?? 0}.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var collectibleBody in collectibleBodies)
            {
                if (collectibleBody == null) throw new InvalidOperationException("RC collectible list contains a missing body.");
                collectibleBody.ValidateOrThrow();
                if (!ids.Add(collectibleBody.StableInstanceId))
                    throw new InvalidOperationException("Duplicate RC stable body id: " + collectibleBody.StableInstanceId);
            }
            if (microScenes == null) DiscoverMicroScenes();
            if (workshopMap == null && growthProfile != GrowthProfileId.GrandDistricts &&
                growthProfile != GrowthProfileId.SourceCampaign && microScenes.Length != 26)
                throw new InvalidOperationException($"RC requires exactly 26 saved micro-scenes; found {microScenes.Length}.");
            if (growthProfile == GrowthProfileId.SourceCampaign)
            {
                var source = ActiveSourceCampaign;
                if (source == null || microScenes.Length == 0)
                    throw new InvalidOperationException("Source campaign requires saved sections and source bindings.");
                source.ValidateOrThrow();
            }
            if (growthProfile == GrowthProfileId.GrandDistricts)
            {
                var recovery = GetComponent<PolarityBrawl.Runtime.CityMaps.GrandDistrictsRecovery>();
                if (microScenes.Length == 0 || recovery == null)
                    throw new InvalidOperationException("Grand Districts requires saved sections and independent recovery.");
                recovery.ValidateOrThrow();
            }
            var receiptBodies = new HashSet<RuntimeCollectibleBody>();
            for (var microSceneIndex = 0; microSceneIndex < microScenes.Length; microSceneIndex++)
            {
                var microScene = microScenes[microSceneIndex];
                microScene.ValidateOrThrow();
                for (var bodyIndex = 0; bodyIndex < microScene.Bodies.Count; bodyIndex++)
                {
                    var receiptBody = microScene.Bodies[bodyIndex];
                    if (!ids.Contains(receiptBody.StableInstanceId) || !receiptBodies.Add(receiptBody))
                        throw new InvalidOperationException("RC micro-scene membership is missing, duplicated, or outside the saved body list: " + receiptBody.StableInstanceId);
                }
            }
            if (receiptBodies.Count != collectibleBodies.Count)
                throw new InvalidOperationException("RC micro-scenes must own every saved collectible exactly once.");
            if (livingTrafficCoordinator == null) DiscoverLivingTraffic();
            if (livingTrafficCoordinator == null)
                throw new InvalidOperationException("RC requires one saved living-traffic coordinator.");
            livingTrafficCoordinator.ValidateOrThrow();
            for (var trafficIndex = 0; trafficIndex < livingTrafficCoordinator.Agents.Count; trafficIndex++)
            {
                var agent = livingTrafficCoordinator.Agents[trafficIndex];
                if (agent == null || !collectibleBodies.Contains(agent.CollectibleBody))
                    throw new InvalidOperationException(
                        "Living-traffic coordinator contains a missing or unregistered collectible body.");
            }
            contactModifier.ValidateOrThrow();
            followCamera.ValidateOrThrow();
            hud.ValidateOrThrow();
            eventAudio.ValidateOrThrow();
        }

        private void BuildBoundaryContract()
        {
            var vertices = new Float2[boundaryVertices.Length];
            for (var i = 0; i < boundaryVertices.Length; i++)
                vertices[i] = new Float2(boundaryVertices[i].x, boundaryVertices[i].y);
            boundary = new ConvexArenaBoundary(vertices);
        }

        private void DiscoverMicroScenes()
        {
            microScenes = gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
        }

        private void DiscoverLivingTraffic()
        {
            var roots = gameObject.scene.GetRootGameObjects();
            var coordinators = roots
                .SelectMany(root => root.GetComponentsInChildren<LivingTrafficCoordinator>(true))
                .ToArray();
            if (coordinators.Length > 1)
                throw new InvalidOperationException(
                    $"RC requires exactly one living-traffic coordinator; found {coordinators.Length}.");
            livingTrafficCoordinator = coordinators.Length == 1 ? coordinators[0] : null;

            var ghostFlows = roots
                .SelectMany(root => root.GetComponentsInChildren<GhostBattleFlowController>(true))
                .ToArray();
            if (ghostFlows.Length > 1)
                throw new InvalidOperationException(
                    $"RC requires at most one ghost battle flow; found {ghostFlows.Length}.");
            ghostBattleFlow = ghostFlows.Length == 1 ? ghostFlows[0] : null;
        }

        private void TickLivingTraffic(Vector3 aperturePosition)
        {
            if (livingTrafficCoordinator == null) return;

            var apertureVelocity = new Vector3(currentVelocity.x, 0f, currentVelocity.y);
            livingTrafficThreatScratch[0] = new LivingTrafficThreatSnapshot(
                aperturePosition,
                apertureVelocity,
                localPlayerDowned ? 0f : PhysicalApertureRadius);
            var threatCount = ghostBattleFlow == null
                ? 1
                : ghostBattleFlow.CopyActiveLivingTrafficThreats(livingTrafficThreatScratch, 1);
            livingTrafficCoordinator.TickFixed(
                Time.fixedTime,
                Time.fixedDeltaTime,
                GameplaySimulationActive,
                boundary,
                livingTrafficThreatScratch,
                threatCount);
            if (!RefreshAndValidateLivingTrafficSpatialCells())
                throw new InvalidOperationException(
                    "A Grounded living-traffic body remained in a stale spatial-index cell.");
        }

        /// <summary>
        /// Refreshes every moving Grounded agent and verifies that lifecycle broad-phase ownership
        /// matches its current Rigidbody position. Production and Editor validation share this path.
        /// </summary>
        public bool RefreshAndValidateLivingTrafficSpatialCells()
        {
            if (livingTrafficCoordinator == null) DiscoverLivingTraffic();
            if (livingTrafficCoordinator == null) return false;

            for (var index = 0; index < livingTrafficCoordinator.Agents.Count; index++)
            {
                var agent = livingTrafficCoordinator.Agents[index];
                var trafficBody = agent == null ? null : agent.CollectibleBody;
                if (trafficBody == null) return false;
                RefreshGroundedSpatialCell(trafficBody);
                if (trafficBody.State != CaptureLifecycleState.Grounded ||
                    !trafficBody.gameObject.activeSelf) continue;
                var expectedCell = SpatialCellFor(trafficBody.Body.position);
                if (!bodySpatialCells.TryGetValue(trafficBody, out var indexedCell) ||
                    !indexedCell.Equals(expectedCell)) return false;
            }
            return true;
        }

        /// <summary>
        /// Seeds the non-serialized living-traffic portion of the broad phase before running the
        /// same freshness assertion used after each production traffic tick. It deliberately avoids
        /// runtime body initialization so saved-scene validation cannot change Rigidbody policy.
        /// </summary>
        public bool ValidateLivingTrafficSpatialIndexContract()
        {
            if (livingTrafficCoordinator == null) DiscoverLivingTraffic();
            if (livingTrafficCoordinator == null) return false;
            groundedBodiesByCell.Clear();
            bodySpatialCells.Clear();
            for (var index = 0; index < livingTrafficCoordinator.Agents.Count; index++)
            {
                var agent = livingTrafficCoordinator.Agents[index];
                if (agent == null || agent.CollectibleBody == null) return false;
                RelocateBodyInSpatialIndex(agent.CollectibleBody);
            }
            return RefreshAndValidateLivingTrafficSpatialCells();
        }

        private void RefreshLivingTrafficCaptureProtection()
        {
            livingTrafficCaptureProtectionScratch.Clear();
            livingTrafficCaptureProtectionScratch.AddRange(apertureEntryBlockedScratch);
            if (livingTrafficCoordinator != null)
            {
                for (var index = 0; index < livingTrafficCoordinator.Agents.Count; index++)
                {
                    var agent = livingTrafficCoordinator.Agents[index];
                    if (agent == null || agent.CollectibleBody == null ||
                        agent.CollectibleBody.State != CaptureLifecycleState.Grounded) continue;
                    livingTrafficCaptureProtectionScratch.Add(agent.CollectibleBody);
                }
            }
            contactModifier?.SetMinimumSupportBodies(minimumCaptureSupportScratch);
            contactModifier?.SetSurfaceSupports(surfaceSupportScratch);
            contactModifier?.SetOpponentCircles(opponentContactCircles);
            contactModifier?.SetCaptureProtectedBodies(livingTrafficCaptureProtectionScratch);
            releasedCaptureScratch.Clear();
            foreach (var body in releasedCaptureBodies) releasedCaptureScratch.Add(body);
            foreach (var body in aperturePassageScratch)
                if (!releasedCaptureBodies.Contains(body)) releasedCaptureScratch.Add(body);
            contactModifier?.SetReleasedCaptureBodies(releasedCaptureScratch);
        }

        private Vector2 ReadMoveIntent()
        {
            if (moveIntentOverrideEnabled) return moveIntentOverride;
            return usingMobileControls ? ReadMobileMoveIntent() : ReadDesktopMoveIntent();
        }

        private Vector2 ReadDesktopMoveIntent()
        {
            if (!GameplaySimulationActive)
            {
                desktopBoostHeld = false;
                desktopBoostRequested = false;
                return Vector2.zero;
            }
#if UNITY_EDITOR
            // Unity's batch test process exposes a synthetic mouse at (0,0). Treating that as a real cursor would
            // inject motion into deterministic physics/camera acceptance tests after they release an override.
            if (Application.isBatchMode)
            {
                desktopBoostHeld = false;
                desktopBoostRequested = false;
                return Vector2.zero;
            }
#endif

            var pointer = (Vector2)Input.mousePosition;
            var camera = followCamera.GameplayCamera;
            var pointerInsideViewport = Input.mousePresent && camera != null && camera.pixelRect.Contains(pointer);
            var pointerOverUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            desktopBoostHeld = Input.GetMouseButton(0) && GameplaySimulationActive;
            desktopBoostRequested = desktopBoostHeld && pointerInsideViewport && !pointerOverUi;

            if (pointerInsideViewport && !pointerOverUi)
                return PointerIntentFromScreenPosition(pointer);

            // Keyboard is deliberately secondary: it is used only when the desktop pointer cannot provide an
            // eligible gameplay direction. Losing application focus always zeros motion instead of falling back.
            var keyboard = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            return keyboard.sqrMagnitude > 0f ? NormalizeIntent(keyboard) : Vector2.zero;
        }

        private Vector2 ReadMobileMoveIntent()
        {
            var controls = hud.MobileControls;
            if (controls == null || !GameplaySimulationActive) return Vector2.zero;

            if (controls.HasPointerOwner)
            {
                if (!TryGetTouch(controls.PointerId, out var ownedTouch) ||
                    ownedTouch.phase == TouchPhase.Ended || ownedTouch.phase == TouchPhase.Canceled)
                {
                    controls.ReleaseOwnedPointer(controls.PointerId);
                    return Vector2.zero;
                }

                controls.ApplyPointerSample(ownedTouch.fingerId, ownedTouch.position, ownedTouch.pressure,
                    ownedTouch.maximumPossiblePressure);
                return MobileIntentInGroundSpace(controls);
            }

            for (var i = 0; i < Input.touchCount; i++)
            {
                var touch = Input.GetTouch(i);
                if (touch.phase != TouchPhase.Began || !IsEligibleFreeZoneTouch(touch)) continue;
                if (!controls.TryBeginJoystick(touch.fingerId, touch.position, touch.pressure,
                        touch.maximumPossiblePressure)) continue;
                return MobileIntentInGroundSpace(controls);
            }

            return Vector2.zero;
        }

        private Vector2 MobileIntentInGroundSpace(MobileControlSurface controls)
        {
            if (controls.PointerRegion != MobilePointerRegion.Joystick) return controls.Intent;
            var camera = followCamera.GameplayCamera;
            return camera == null
                ? Vector2.zero
                : JoystickMath.MapScreenIntentToGround(controls.Intent, camera.transform.right, camera.transform.up);
        }

        private bool IsEligibleFreeZoneTouch(Touch touch)
        {
            if (PresentationState != ArenaPresentationState.Playing || touch.fingerId < 0) return false;
            var controls = hud.MobileControls;
            if (controls == null) return false;
            if (RectTransformUtility.RectangleContainsScreenPoint(controls.JoystickTouchTarget, touch.position))
                return false;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(touch.fingerId))
                return false;

            return controls.CanBeginJoystick(touch.position);
        }

        private Vector2 PointerIntentFromScreenPosition(Vector2 pointer)
        {
            var ray = followCamera.GameplayCamera.ScreenPointToRay(pointer);
            var plane = new Plane(Vector3.up, new Vector3(0f, supportTopY, 0f));
            if (!plane.Raycast(ray, out var distance)) return Vector2.zero;
            var world = ray.GetPoint(distance);
            var delta = new Vector2(world.x - apertureRoot.position.x, world.z - apertureRoot.position.z) / pointerFullSpeedDistance;
            return NormalizeIntent(delta);
        }

        private static bool TryGetTouch(int fingerId, out Touch result)
        {
            for (var i = 0; i < Input.touchCount; i++)
            {
                var touch = Input.GetTouch(i);
                if (touch.fingerId != fingerId) continue;
                result = touch;
                return true;
            }

            result = default;
            return false;
        }

        private static Vector2 NormalizeIntent(Vector2 input)
        {
            var normalized = MoveIntentMath.Normalize(input.x, input.y);
            return new Vector2(normalized.X, normalized.Y);
        }

        private void RefreshControlProfile(bool force)
        {
            var requestedMobile = ControlPlatformProfile.ShouldUseMobile(
                Application.platform, Application.isMobilePlatform,
                WebGlControlDeviceProbe.IsGenuineMobileOrCoarseDevice, controlModeOverride);
            if (!force && requestedMobile == usingMobileControls) return;

            usingMobileControls = requestedMobile;
            var controls = hud == null ? null : hud.MobileControls;
            if (controls != null)
            {
                controls.ResetInput();
                controls.SetMobileMode(usingMobileControls);
                controls.SetGameplayActive(GameplaySimulationActive);
            }
            desktopBoostHeld = false;
            desktopBoostRequested = false;
            turboReserve.SuspendRequest();
            moveIntent = Vector2.zero;
            currentVelocity = Vector2.zero;
        }

        private void ApplyTurboPresentation()
        {
            if (hud != null)
            {
                hud.SetTurboState(turboReserve.Normalized, turboReserve.Phase);
                if (hud.MobileControls != null)
                    hud.MobileControls.SetBoostActive(usingMobileControls && turboReserve.IsActive);
            }
            UpdateWindBoostPresentation();
        }

        private void UpdateWindBoostPresentation()
        {
            if (windBoostParticles == null) return;
            if (BoostActive)
            {
                if (!windBoostParticles.isEmitting) windBoostParticles.Play(true);
                return;
            }

            if (windBoostParticles.isEmitting)
                windBoostParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        private void ResetTransientControls(bool updateHud = true)
        {
            if (eventAudio != null) eventAudio.StopGameplay();
            moveIntent = Vector2.zero;
            currentVelocity = Vector2.zero;
            desktopBoostHeld = false;
            desktopBoostRequested = false;
            turboReserve.SuspendRequest();
            if (updateHud && hud != null && hud.MobileControls != null)
            {
                hud.MobileControls.ResetInput();
                hud.MobileControls.SetBoostActive(false);
            }
            if (windBoostParticles != null)
                windBoostParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (updateHud && hud != null) hud.SetTurboState(turboReserve.Normalized, turboReserve.Phase);
        }

        public void SetPlatformSuspended(bool suspended)
        {
            if (platformSuspended == suspended) return;
            platformSuspended = suspended;
            if (suspended) ResetTransientControls();
            // Revoke input in the suspension callback, before another touch can arrive.
            hud?.MobileControls?.SetGameplayActive(GameplaySimulationActive);
            ApplySimulationTimeScale();
        }

        public void SetTutorialBlocked(bool blocked)
        {
            if (tutorialBlocked == blocked) return;
            tutorialBlocked = blocked;
            ResetTransientControls();
            ApplySimulationTimeScale();
        }

        private void ApplySimulationTimeScale()
        {
            if (eventAudio != null) eventAudio.SetGameplayActive(GameplaySimulationActive);
            if (!GameplaySimulationActive) livingTrafficCoordinator?.SuspendRuntime();
            Time.timeScale = GameplaySimulationActive ? 1f : 0f;
        }

        private static readonly ProfilerMarker PerformanceMarker = new("PB.Capture.Lifecycle");
        private static readonly ProfilerMarker RenderCullingMarker = new("PB.Capture.RenderCulling");

        private void EvaluateCollectibleLifecycle(
            Vector3 localAperturePosition,
            bool motorTouchedBoundary,
            out int candidateCount,
            out int boundsQueryCount,
            out int fitQueryCount,
            out int overlapCount)
        {
            using var sample = PerformanceMarker.Auto();
            minimumCaptureSupportScratch.Clear();
            aperturePassageScratch.Clear();
            apertureEntryBlockedScratch.Clear();
            surfaceSupportScratch.Clear();
            candidateCount = 0;
            boundsQueryCount = 0;
            fitQueryCount = 0;
            overlapCount = 0;
            var now = Time.fixedTime;
            CollectSharedCaptureCandidates(localAperturePosition);
            candidateCount = lifecycleCandidateScratch.Count;
            for (var i = 0; i < lifecycleCandidateScratch.Count; i++)
            {
                var collectibleBody = lifecycleCandidateScratch[i];
                if (!collectibleBody.gameObject.activeSelf || collectibleBody.IsRevealInProgress ||
                    collectibleBody.IsTransportCarried) continue;
                var captureSource = CaptureSourceFor(collectibleBody);
                var aperturePosition = captureSource.Position;
                var apertureRadius = captureSource.Radius;
                AddOpponentContactCircle(collectibleBody, captureSource);
                var bodyPosition = collectibleBody.Body.position;
                var dx = bodyPosition.x - aperturePosition.x;
                var dz = bodyPosition.z - aperturePosition.z;
                var approximateFootprintRadius = collectibleBody.CaptureBroadphaseRadius;
                var physicalApertureBody = collectibleBody.CapturePolicy == CapturePolicy.PhysicalAperture;
                var overlapsAperture = physicalApertureBody && dx * dx + dz * dz <=
                                       (apertureRadius + approximateFootprintRadius) * (apertureRadius + approximateFootprintRadius);
                if (overlapsAperture) overlapCount++;
#if UNITY_EDITOR
                ObserveWorkshop(collectibleBody, "Broadphase", aperturePosition, apertureRadius, overlapsAperture);
#endif

                // A settled body outside the aperture cannot change lifecycle state. Avoid touching any collider
                // bounds for that overwhelmingly common case; the baseline was 255 queries per physics tick for
                // fewer than 0.1 actual aperture overlaps on average.
                if (!overlapsAperture && collectibleBody.State == CaptureLifecycleState.Grounded)
                {
                    apertureFitConfirmedBodies.Remove(collectibleBody);
                    collectibleBody.SetUprightRimLock(false);
                    continue;
                }

                var bounds = collectibleBody.VisibleWorldBounds;
                boundsQueryCount++;
                // A fall changes the projection of the original capture envelope.
                // Revalidate it instead of carrying a fit cached in the upright pose.
                if (collectibleBody.HasTemporaryLocomotionShape && collectibleBody.State == CaptureLifecycleState.Grounded)
                    apertureFitConfirmedBodies.Remove(collectibleBody);
                var fullyInsideAperture = false;
                var fullyInsideEvaluated = false;
#if UNITY_EDITOR
                // An actively observed body keeps the original early evaluation so the
                // Eligibility observation reports the real value; everything else defers
                // it until after the size-eligibility early-out.
                if (overlapsAperture && WorkshopObservedBody == collectibleBody && WorkshopObserved != null)
                {
                    fitQueryCount++;
                    fullyInsideAperture = collectibleBody.IsFullyInsideAperture(aperturePosition, apertureRadius);
                    fullyInsideEvaluated = true;
                }
#endif
                // Size eligibility is translation-independent. A fitting crate
                // can still tip from real rim support when its centre of mass
                // passes over the opening; only geometry that is truly larger
                // than the opening must wait for growth.
                var fullGeometryFitsOpening = collectibleBody.IsCaptureEligible(apertureRadius * 2f);
#if UNITY_EDITOR
                ObserveWorkshop(collectibleBody, "Eligibility", aperturePosition, apertureRadius,
                    overlapsAperture, fullGeometryFitsOpening, fullyInsideAperture);
#endif
                if (collectibleBody.State == CaptureLifecycleState.Grounded && !fullGeometryFitsOpening)
                {
                    apertureFitConfirmedBodies.Remove(collectibleBody);
                    apertureEntryBlockedScratch.Add(collectibleBody);
                    collectibleBody.SetUprightRimLock(false);
                    continue;
                }
                if (overlapsAperture && !fullyInsideEvaluated)
                {
                    fitQueryCount++;
                    fullyInsideAperture = collectibleBody.IsFullyInsideAperture(aperturePosition, apertureRadius);
                }
                // The real near-surface section supplies the existing rim
                // support for a fitting object during a partial entry. Fully
                // inside bodies skip the query — except an observed body, which
                // keeps the base evaluation so its Surface observation is real.
                var evaluateSection = overlapsAperture && !fullyInsideAperture;
#if UNITY_EDITOR
                if (overlapsAperture && fullyInsideAperture &&
                    WorkshopObservedBody == collectibleBody && WorkshopObserved != null)
                    evaluateSection = true;
#endif
                var sectionInsideAperture = evaluateSection &&
                    collectibleBody.IsSurfaceSectionInsideAperture(aperturePosition, apertureRadius, supportTopY);
                var sizeEligible = fullyInsideAperture || sectionInsideAperture || !enforceConservativeCaptureFit ||
                                   fullGeometryFitsOpening;
                var passageClear = fullyInsideAperture || sectionInsideAperture;
                var centre = collectibleBody.Body.worldCenterOfMass - aperturePosition;
                var centreOverOpening = centre.x * centre.x + centre.z * centre.z < apertureRadius * apertureRadius;
                // The surface-support sweep is the most expensive per-body query,
                // so run it only when a consumer can use the result. Contacts are
                // published only while the passage stays blocked, and once the
                // passage is clear the living-capture gate short-circuits —
                // centreSupported then matters only for rail-part acceleration,
                // which additionally requires the fit, surface-height and
                // centre-over-opening premises below. A Workshop-observed body
                // always computes so its Surface observation stays real.
                var needsSurfaceSupport = overlapsAperture && !fullyInsideAperture &&
                                          (!passageClear ||
                                           bounds.min.y <= supportTopY + .04f && centreOverOpening &&
                                           fullGeometryFitsOpening &&
                                           collectibleBody.TryGetComponent<CityMaps.GrandDistrictsRailPart>(out _));
#if UNITY_EDITOR
                if (overlapsAperture && !fullyInsideAperture &&
                    WorkshopObservedBody == collectibleBody && WorkshopObserved != null)
                    needsSurfaceSupport = true;
#endif
                var centreSupported = false;
                var points = needsSurfaceSupport
                    ? collectibleBody.CaptureSurfaceSupport(aperturePosition, apertureRadius, supportTopY, out centreSupported)
                    : default;
#if UNITY_EDITOR
                ObserveWorkshop(collectibleBody, "Surface", aperturePosition, apertureRadius, overlapsAperture,
                    fullGeometryFitsOpening, fullyInsideAperture, sectionInsideAperture, centreSupported, points);
#endif
                // No contacts while airborne is not loss of floor support. Only a
                // body at the actual surface may yield its living motor to tipping.
                var lostFloorSupport = bounds.min.y <= supportTopY + .04f &&
                                       centreOverOpening && !centreSupported;
                if (fullGeometryFitsOpening && lostFloorSupport &&
                    collectibleBody.TryGetComponent<CityMaps.GrandDistrictsRailPart>(out var railPart))
                    railPart.AccelerateUnsupportedFall(collectibleBody.Body);
                if (overlapsAperture && !passageClear)
                    AddCaptureSurfaceSupports(collectibleBody, points, lostFloorSupport);
                if (passageClear && sizeEligible)
                {
                    apertureFitConfirmedBodies.Add(collectibleBody);
                    aperturePassageScratch.Add(collectibleBody);
                }
                var fitConfirmed = apertureFitConfirmedBodies.Contains(collectibleBody);
                var physicalCaptureActive = fitConfirmed &&
                                            (collectibleBody.State == CaptureLifecycleState.RimContact ||
                                             collectibleBody.State == CaptureLifecycleState.Falling);
                // Real contact geometry supplies support and torque at the rim.
                // An upright lock would keep a narrow trunk hanging above the opening.
                collectibleBody.SetUprightRimLock(false);

                // The aperture has no collider by design, so moving it beneath a settled body cannot wake that
                // body's cached support pair. ContactModifyEvent only receives an awake pair. Wake overlapping
                // physical bodies so the floor contacts can be re-evaluated. The modifier removes only points
                // inside the visible opening and always retains support outside it.
                if (overlapsAperture && !collectibleBody.Body.isKinematic &&
                    collectibleBody.Body.IsSleeping())
                    collectibleBody.Body.WakeUp();
                // A fully contained descent permanently clears the old floor pair.
                // Partial passage is rechecked each tick against the surface section.
                if (fitConfirmed && bounds.max.y < supportTopY - ProductionCaptureCommitTopClearance &&
                    bounds.min.y < supportTopY - 0.035f && collectibleBody.Body.linearVelocity.y < -0.2f)
                    releasedCaptureBodies.Add(collectibleBody);
                if (physicalCaptureActive && (passageClear || releasedCaptureBodies.Contains(collectibleBody)))
                    ApplyPhysicalCaptureForces(collectibleBody);

                switch (collectibleBody.State)
                {
                    case CaptureLifecycleState.Grounded:
                    {
                        var livingCaptureAllowed = livingTrafficCoordinator == null ||
                                                   !livingTrafficCoordinator.TryGetAgent(
                                                       collectibleBody,
                                                       out var livingAgent) ||
                                                   (passageClear || sizeEligible && lostFloorSupport) &&
                                                   livingAgent.CanBeginCapture(captureSource.Boost);
                        // A broad-phase circle overlap alone must not detach an
                        // anchored stadium neighbour. Release only when its real
                        // visible geometry has a clear passage through the opening.
                        var stadiumCaptureAllowed = !collectibleBody.IsIndependentStadiumSection || fullyInsideAperture;
                        if (overlapsAperture && livingCaptureAllowed && stadiumCaptureAllowed)
                        {
                            captureOwners[collectibleBody] = captureSource;
                            collectibleBody.TransitionTo(CaptureLifecycleState.RimContact, now);
                            activeLifecycleBodies.Add(collectibleBody);
                        }
                        break;
                    }
                    case CaptureLifecycleState.RimContact:
                        if (!releasedCaptureBodies.Contains(collectibleBody) &&
                            !overlapsAperture && bounds.min.y >= supportTopY - 0.025f &&
                            CanReanchorOnGround(collectibleBody, bounds))
                        {
                            ReturnBodyToGrounded(collectibleBody, now);
                        }
                        else if ((!enforceConservativeCaptureFit || fitConfirmed) && bounds.min.y <= supportTopY - ProductionCaptureCommitDepth &&
                                 bounds.max.y <= supportTopY - ProductionCaptureCommitTopClearance)
                        {
                            collectibleBody.TransitionTo(CaptureLifecycleState.Falling, now);
                            if (!captureOwners.TryGetValue(collectibleBody, out var fallingOwner) || fallingOwner.Id == null)
                                eventAudio.PlayObjectFalling(collectibleBody);
                        }
                        else if (passageClear &&
                                 (bounds.min.y < supportTopY - 0.035f ||
                                 (collectibleBody.Body.linearVelocity.y < -0.2f && bodyPosition.y < supportTopY - 0.01f))
                                )
                        {
                            collectibleBody.TransitionTo(CaptureLifecycleState.Falling, now);
                            if (!captureOwners.TryGetValue(collectibleBody, out var fallingOwner) || fallingOwner.Id == null)
                                eventAudio.PlayObjectFalling(collectibleBody);
                        }
                        break;
                    case CaptureLifecycleState.Falling:
                        if ((!enforceConservativeCaptureFit || fitConfirmed) && bounds.min.y <= supportTopY - ProductionCaptureCommitDepth &&
                            bounds.max.y <= supportTopY - ProductionCaptureCommitTopClearance &&
                            now - collectibleBody.StateEnteredAt + 0.0001f >= ProductionMinimumFallingSeconds)
                        {
                            CommitCollectible(collectibleBody, now);
                        }
                        else if (!releasedCaptureBodies.Contains(collectibleBody) && !overlapsAperture &&
                                 bounds.min.y >= supportTopY - 0.025f &&
                                 collectibleBody.Body.linearVelocity.y > -0.2f &&
                                 CanReanchorOnGround(collectibleBody, bounds))
                        {
                            ReturnBodyToGrounded(collectibleBody, now);
                        }
                        else if (overlapsAperture && !fitConfirmed &&
                                 bounds.max.y >= supportTopY - ProductionCaptureCommitTopClearance &&
                                 collectibleBody.Body.linearVelocity.y >= -0.05f)
                        {
                            collectibleBody.TransitionTo(CaptureLifecycleState.RimContact, now);
                        }
                        break;
                    case CaptureLifecycleState.CaptureCommitted:
                        if (bounds.max.y < supportTopY - ApertureVisualContract.DepthForOpening(captureSource.Diameter * ApertureVisualContract.OuterRadius * 2f / GrowthCurve.BaseDiameter) - 0.1f)
                        {
                            collectibleBody.Pool(now);
                            captureOwners.Remove(collectibleBody);
                            releasedCaptureBodies.Remove(collectibleBody);
                            activeLifecycleBodies.Remove(collectibleBody);
                            RelocateBodyInSpatialIndex(collectibleBody);
                        }
                        break;
                }
            }
        }

        private void CollectLifecycleCandidates(Vector3 aperturePosition, float apertureRadius,
            bool includeActiveBodies, HashSet<SpatialCell> visitedCells)
        {
            lifecycleCandidateScratch.Clear();
            var searchRadius = apertureRadius + maximumPlacementClearanceRadius;
            var minimumX = Mathf.FloorToInt((aperturePosition.x - searchRadius) / CollectibleSpatialCellSize);
            var maximumX = Mathf.FloorToInt((aperturePosition.x + searchRadius) / CollectibleSpatialCellSize);
            var minimumZ = Mathf.FloorToInt((aperturePosition.z - searchRadius) / CollectibleSpatialCellSize);
            var maximumZ = Mathf.FloorToInt((aperturePosition.z + searchRadius) / CollectibleSpatialCellSize);
            for (var x = minimumX; x <= maximumX; x++)
            for (var z = minimumZ; z <= maximumZ; z++)
            {
                var cell = new SpatialCell(x, z);
                if (!visitedCells.Add(cell) || !groundedBodiesByCell.TryGetValue(cell, out var bodies)) continue;
                for (var bodyIndex = 0; bodyIndex < bodies.Count; bodyIndex++)
                {
                    var body = bodies[bodyIndex];
                    if (body.State == CaptureLifecycleState.Grounded && body.gameObject.activeSelf &&
                        !body.IsRevealInProgress && !body.IsTransportCarried)
                        lifecycleCandidateScratch.Add(body);
                }
            }

            // Non-grounded bodies must finish their lifecycle even if the aperture immediately moves to another
            // spatial cell. Copying this tiny set into the preallocated scratch also permits transitions/removals.
            if (!includeActiveBodies) return;
            foreach (var body in activeLifecycleBodies)
                if (body.State != CaptureLifecycleState.Grounded && body.gameObject.activeSelf &&
                    !body.IsRevealInProgress)
                    lifecycleCandidateScratch.Add(body);
        }

        private void RebuildCollectibleSpatialIndex()
        {
            groundedBodiesByCell.Clear();
            bodySpatialCells.Clear();
            activeLifecycleBodies.Clear();
            lifecycleCandidateScratch.Clear();
            maximumPlacementClearanceRadius = 0f;
            for (var i = 0; i < collectibleBodies.Count; i++)
            {
                var body = collectibleBodies[i];
                maximumPlacementClearanceRadius = Mathf.Max(
                    maximumPlacementClearanceRadius, body.PlacementClearanceRadius);
                RelocateBodyInSpatialIndex(body);
                if (body.State != CaptureLifecycleState.Grounded && body.State != CaptureLifecycleState.Pooled)
                    activeLifecycleBodies.Add(body);
            }
        }

        private void RelocateBodyInSpatialIndex(RuntimeCollectibleBody body)
        {
            if (bodySpatialCells.TryGetValue(body, out var previousCell) &&
                groundedBodiesByCell.TryGetValue(previousCell, out var previousBodies))
            {
                previousBodies.Remove(body);
                if (previousBodies.Count == 0) groundedBodiesByCell.Remove(previousCell);
            }

            var cell = SpatialCellFor(body.Body.position);
            if (!groundedBodiesByCell.TryGetValue(cell, out var bodies))
            {
                bodies = new List<RuntimeCollectibleBody>();
                groundedBodiesByCell.Add(cell, bodies);
            }
            bodies.Add(body);
            bodySpatialCells[body] = cell;
        }

        private bool CanReanchorOnGround(RuntimeCollectibleBody body, Bounds bounds)
        {
            // An anchored neighbour (including a fallen tree) must not become
            // a frozen obstruction merely because the aperture moved away.
            if (!body.IsAnchoredWhileGrounded) return true;
            if (bounds.min.y > supportTopY + .05f || body.Body.linearVelocity.sqrMagnitude >= .04f ||
                body.Body.angularVelocity.sqrMagnitude >= .04f) return false;
            var floor = contactModifier.SupportCollider;
            var origin = new Vector3(bounds.center.x, bounds.min.y + .1f, bounds.center.z);
            return floor != null && floor.enabled && floor.Raycast(new Ray(origin, Vector3.down), out _, .2f);
        }

        private void ReturnBodyToGrounded(RuntimeCollectibleBody body, float now)
        {
            captureOwners.Remove(body);
            body.TransitionTo(CaptureLifecycleState.Grounded, now);
            releasedCaptureBodies.Remove(body);
            activeLifecycleBodies.Remove(body);
            apertureFitConfirmedBodies.Remove(body);
            RelocateBodyInSpatialIndex(body);
        }

        private void RefreshCollectibleRenderCulling()
        {
            if (Time.unscaledTime < nextRenderCullingUpdate) return;
            using var sample = RenderCullingMarker.Auto();
            nextRenderCullingUpdate = Time.unscaledTime + 0.25f;
            var camera = followCamera == null ? null : followCamera.GameplayCamera;
            var cameraPosition = camera != null ? camera.transform.position : Vector3.zero;
            var cameraForward = camera != null ? camera.transform.forward : Vector3.forward;
            var cameraOrthographic = camera != null && camera.orthographic;
            var cameraOrthographicSize = camera != null ? camera.orthographicSize : 0f;
            var cameraFieldOfView = camera != null ? camera.fieldOfView : 0f;
            var aperturePosition = apertureBody.position;
            var apertureRadius = PhysicalApertureRadius;
            var viewportPixelHeight = Screen.height;
            for (var i = 0; i < collectibleBodies.Count; i++)
            {
                var body = collectibleBodies[i];
                RefreshGroundedSpatialCell(body);
                body.RefreshRenderCulling(camera, cameraPosition, cameraForward,
                    cameraOrthographic, cameraOrthographicSize, cameraFieldOfView,
                    aperturePosition, apertureRadius, viewportPixelHeight);
            }
        }

        private void RefreshGroundedSpatialCell(RuntimeCollectibleBody body)
        {
            if (body.State != CaptureLifecycleState.Grounded || !body.gameObject.activeSelf) return;
            var currentCell = SpatialCellFor(body.Body.position);
            if (bodySpatialCells.TryGetValue(body, out var indexedCell) && indexedCell.Equals(currentCell)) return;

            // A grounded body can still be displaced by another dynamic body. Refreshing cell ownership with the
            // existing 4 Hz culling scan keeps the broad phase correct without restoring the old 255-body
            // per-physics-tick walk.
            RelocateBodyInSpatialIndex(body);
        }

        private static SpatialCell SpatialCellFor(Vector3 position)
        {
            return new SpatialCell(
                Mathf.FloorToInt(position.x / CollectibleSpatialCellSize),
                Mathf.FloorToInt(position.z / CollectibleSpatialCellSize));
        }

        internal void CapturePerformanceState(
            out int activeBodyCount,
            out int awakeBodyCount,
            out int sleepingBodyCount,
            out int kinematicBodyCount,
            out int groundedBodyCount,
            out int rimBodyCount,
            out int fallingBodyCount,
            out int committedBodyCount,
            out int pooledBodyCount,
            out int renderCulledBodyCount,
            out int groundedOptimizedPhysicsCount,
            out int activeHighFidelityPhysicsCount,
            out int unexpectedPhysicsPolicyCount)
        {
            activeBodyCount = 0;
            awakeBodyCount = 0;
            sleepingBodyCount = 0;
            kinematicBodyCount = 0;
            groundedBodyCount = 0;
            rimBodyCount = 0;
            fallingBodyCount = 0;
            committedBodyCount = 0;
            pooledBodyCount = 0;
            renderCulledBodyCount = 0;
            groundedOptimizedPhysicsCount = 0;
            activeHighFidelityPhysicsCount = 0;
            unexpectedPhysicsPolicyCount = 0;
            for (var i = 0; i < collectibleBodies.Count; i++)
            {
                var collectibleBody = collectibleBodies[i];
                if (collectibleBody == null) continue;
                if (collectibleBody.IsRenderCulled) renderCulledBodyCount++;
                switch (collectibleBody.State)
                {
                    case CaptureLifecycleState.Grounded:
                        groundedBodyCount++;
                        break;
                    case CaptureLifecycleState.RimContact:
                        rimBodyCount++;
                        break;
                    case CaptureLifecycleState.Falling:
                        fallingBodyCount++;
                        break;
                    case CaptureLifecycleState.CaptureCommitted:
                        committedBodyCount++;
                        break;
                    case CaptureLifecycleState.Pooled:
                        pooledBodyCount++;
                        break;
                }

                if (!collectibleBody.gameObject.activeSelf) continue;
                activeBodyCount++;
                var rigidbody = collectibleBody.Body;
                if (collectibleBody.State == CaptureLifecycleState.Grounded &&
                    rigidbody.collisionDetectionMode == CollisionDetectionMode.Discrete &&
                    rigidbody.interpolation == RigidbodyInterpolation.None)
                {
                    groundedOptimizedPhysicsCount++;
                }
                else if ((collectibleBody.State == CaptureLifecycleState.RimContact ||
                          collectibleBody.State == CaptureLifecycleState.Falling ||
                          collectibleBody.State == CaptureLifecycleState.CaptureCommitted) &&
                         rigidbody.collisionDetectionMode != CollisionDetectionMode.Discrete &&
                         rigidbody.interpolation == RigidbodyInterpolation.Interpolate)
                {
                    activeHighFidelityPhysicsCount++;
                }
                else if (!rigidbody.isKinematic)
                {
                    unexpectedPhysicsPolicyCount++;
                }
                if (rigidbody.isKinematic)
                {
                    kinematicBodyCount++;
                }
                else if (rigidbody.IsSleeping())
                {
                    sleepingBodyCount++;
                }
                else
                {
                    awakeBodyCount++;
                }
            }
        }

        private static void ApplyPhysicalCaptureForces(RuntimeCollectibleBody collectibleBody)
        {
            var rigidbody = collectibleBody.Body;
            if (rigidbody.isKinematic) return;
            // Capture has already lost support. Acceleration is strictly vertical;
            // a moving aperture must never drag a prop horizontally across the floor.
            rigidbody.AddForce(Vector3.down * ProductionCaptureDownwardAcceleration, ForceMode.Acceleration);
        }

        private void CommitCollectible(RuntimeCollectibleBody collectibleBody, float now)
        {
            apertureFitConfirmedBodies.Remove(collectibleBody);
            collectibleBody.TransitionTo(CaptureLifecycleState.CaptureCommitted, now);
            var captureValueHalfUnits = collectibleBody.ValueHalfUnits;
            if (livingTrafficCoordinator != null &&
                livingTrafficCoordinator.TryGetAgent(collectibleBody, out var livingAgent))
            {
                captureValueHalfUnits = livingAgent.ResolveCaptureValueHalfUnits(captureValueHalfUnits);
            }
            RecordCommittedScore(collectibleBody, captureValueHalfUnits);
            if (collectibleBody.TryGetComponent<CargoTruck>(out var cargoTruck))
                cargoTruck.CommitRemainingLoad(now);
            if (!captureOwners.TryGetValue(collectibleBody, out var owner) || owner.Id == null)
            {
                eventAudio.PlayObjectCapture(collectibleBody);
                BeginGrowthTweenForCurrentScore();
            }
        }

        internal void CommitCarriedCargo(CargoTruck owner, RuntimeCollectibleBody food, float now)
        {
            if (owner == null || owner.Carrier.CollectibleBody.gameObject.scene != gameObject.scene ||
                !collectibleBodies.Contains(food))
                throw new InvalidOperationException("Carrier cargo must belong to this session's saved roster.");
            if (captureOwners.TryGetValue(owner.Carrier.CollectibleBody, out var carrierSource)) captureOwners[food] = carrierSource;
            food.CommitWithCapturedCarrier(owner, now);
            RecordCommittedScore(food, food.ValueHalfUnits);
            food.Pool(now);
            captureOwners.Remove(food);
            activeLifecycleBodies.Remove(food);
            apertureFitConfirmedBodies.Remove(food);
            releasedCaptureBodies.Remove(food);
            RelocateBodyInSpatialIndex(food);
        }

        private void RecordCommittedScore(RuntimeCollectibleBody collectibleBody, int valueHalfUnits)
        {
            if (capturedGenerations.TryGetValue(collectibleBody, out var generation) && generation == collectibleBody.Generation)
                throw new InvalidOperationException("Duplicate shared capture: " + collectibleBody.StableInstanceId);
            capturedGenerations[collectibleBody] = collectibleBody.Generation;
            if (captureOwners.TryGetValue(collectibleBody, out var owner) && !owner.IsLocal)
            {
                ghostBattleFlow?.TryCreditArenaCapture(owner.Id, valueHalfUnits);
                return;
            }
            if (!scoreLedger.TryCommit(collectibleBody.StableInstanceId, collectibleBody.Generation, valueHalfUnits))
                throw new InvalidOperationException(
                    $"Duplicate score commit escaped lifecycle guard: {collectibleBody.StableInstanceId} generation {collectibleBody.Generation}");
            scoreEventCount++;
            ScoreCommitted?.Invoke(collectibleBody, valueHalfUnits);
        }

        private void BeginGrowthTweenForCurrentScore()
        {
#if UNITY_EDITOR
            if(workshopHeldDiameter>0){SetApertureDiameterForValidation(workshopHeldDiameter);return;}
#endif
            var level = GrowthCurve.LevelFor(scoreLedger.ScoreHalfUnits, growthProfile);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (debugSizeLevel > 0) level = debugSizeLevel;
#endif
            var newTarget = GrowthCurve.DiameterForLevel(level, growthProfile);
            if (Mathf.Abs(newTarget - tweenTargetDiameter) > 0.0001f)
            {
                if (newTarget > tweenTargetDiameter) eventAudio.PlayGrowth();
                tweenStartDiameter = visualDiameter;
                tweenTargetDiameter = newTarget;
                tweenElapsed = 0f;
            }
        }

        private void UpdateGrowthTween()
        {
            if (Mathf.Abs(visualDiameter - tweenTargetDiameter) <= 0.0001f)
            {
                visualDiameter = tweenTargetDiameter;
                return;
            }
            tweenElapsed = Mathf.Min(GrowthCurve.TweenDuration, tweenElapsed + Time.deltaTime);
            var t = Mathf.SmoothStep(0f, 1f, tweenElapsed / GrowthCurve.TweenDuration);
            visualDiameter = Mathf.Lerp(tweenStartDiameter, tweenTargetDiameter, t);
            contactModifier.SetContactCircle(apertureRoot.position, PhysicalApertureRadius);
        }

        private void ApplyAperturePresentation(bool force)
        {
            var ratio = visualDiameter / GrowthCurve.BaseDiameter;
            apertureVisualRoot.localScale = new Vector3(ratio, 1f, ratio);
            stencilController?.SetCavityDepth(VisibleBowlDepth);
            var hasIntent = moveIntent.magnitude >= MoveIntentMath.DefaultDeadZone;
            var direction = hasIntent ? moveIntent.normalized : lastDirection;
            if (direction.sqrMagnitude > 0f)
            {
                var targetYaw = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
                var currentYaw = controlFeedbackRoot.localEulerAngles.y;
                var yaw = force
                    ? targetYaw
                    : Mathf.SmoothDampAngle(currentYaw, targetYaw, ref feedbackYawVelocity, 0.075f,
                        Mathf.Infinity, Time.unscaledDeltaTime);
                controlFeedbackRoot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            }

            // Feedback stays fixed-size while the aperture Visual scales. The compact chevron remains just beyond
            // the progress-tick band without becoming a dominant gameplay object.
            var chevronCenterZ = visualDiameter * 0.5f + 0.55f;
            controlChevronUnderlayRenderer.transform.localPosition = new Vector3(0f, 0.069f, chevronCenterZ);
            controlChevronRenderer.transform.localPosition = new Vector3(0f, 0.072f, chevronCenterZ);
            // Negative start speed emits away from the aperture. Anchor behind the rear rim so no
            // boost streak can begin inside or cross the opening as the aperture grows.
            windBoostParticles.transform.localPosition =
                new Vector3(0f, 0.065f, -(visualDiameter * 0.5f + 0.22f));
            var alpha = BoostActive ? 0.56f : hasIntent ? 0.44f : 0.26f;
            ApplyRendererColor(controlChevronUnderlayRenderer, ChevronUnderlayColor, alpha * 0.32f);
            ApplyRendererColor(controlChevronRenderer, ChevronGrayColor, alpha);
            var boundaryActive = Time.unscaledTime < boundaryFeedbackUntil;
            apertureRimRenderer.sharedMaterial = boundaryActive ? boundaryRimMaterial : normalRimMaterial;
            ApplyAppearanceRimTint(boundaryActive);
            var progress = GrowthCurve.Progress01(scoreLedger.ScoreHalfUnits, growthProfile);
            var activeSegments = Mathf.CeilToInt(progress * progressSegments.Count - 0.0001f);
            for (var i = 0; i < progressSegments.Count; i++)
            {
                ProgressRingVisual.Apply(progressSegments[i].transform);
                var active = i < activeSegments;
                if (force || progressSegments[i].activeSelf != active) progressSegments[i].SetActive(active);
            }
        }

        /// <summary>
        /// Per-renderer rim tint from the selected profile appearance. The tint lives in a
        /// MaterialPropertyBlock, so shared rim materials and other aperture renderers keep their
        /// authored look. Boundary feedback clears the block so its warning material stays readable.
        /// </summary>
        private void ApplyAppearanceRimTint(bool boundaryActive)
        {
            var tint = Appearance.PlayerAppearanceCatalog
                .Resolve(PlayerProfileService.Profile.selectedAppearance).RimColor;
            if (rimTintApplied && rimTintColor == tint && rimTintBoundary == boundaryActive) return;
            rimTintApplied = true;
            rimTintColor = tint;
            rimTintBoundary = boundaryActive;
            if (rimPropertyBlock == null) rimPropertyBlock = new MaterialPropertyBlock();
            if (boundaryActive) rimPropertyBlock.Clear();
            else
            {
                rimPropertyBlock.SetColor(BaseColorProperty, tint);
                rimPropertyBlock.SetColor(ColorProperty, tint);
            }
            apertureRimRenderer.SetPropertyBlock(rimPropertyBlock);
        }

        private void ApplyRendererColor(Renderer targetRenderer, Color baseColor, float alpha)
        {
            if (targetRenderer == null) return;
            if (chevronPropertyBlock == null) chevronPropertyBlock = new MaterialPropertyBlock();
            var color = baseColor;
            color.a = Mathf.Clamp01(alpha);
            targetRenderer.GetPropertyBlock(chevronPropertyBlock);
            chevronPropertyBlock.SetColor(BaseColorProperty, color);
            chevronPropertyBlock.SetColor(ColorProperty, color);
            targetRenderer.SetPropertyBlock(chevronPropertyBlock);
        }

        private void PublishSnapshot()
        {
            Snapshot = new GameplaySnapshot(scoreLedger.ScoreHalfUnits, visualDiameter, visualDiameter, growthProfile);
            snapshotRevision++;
            lastPublishedFrame = Time.frameCount;
            hud.ApplySnapshot(Snapshot, snapshotRevision, lastPublishedFrame);
            SnapshotChanged?.Invoke(Snapshot);
        }

        private readonly struct SpatialCell : IEquatable<SpatialCell>
        {
            private readonly int x;
            private readonly int z;

            public SpatialCell(int x, int z)
            {
                this.x = x;
                this.z = z;
            }

            public bool Equals(SpatialCell other) => x == other.x && z == other.z;
            public override bool Equals(object obj) => obj is SpatialCell other && Equals(other);
            public override int GetHashCode() => unchecked(x * 397 ^ z);
        }
    }
}
