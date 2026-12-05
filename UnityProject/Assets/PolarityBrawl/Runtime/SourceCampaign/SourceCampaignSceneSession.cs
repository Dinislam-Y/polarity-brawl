using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Runtime.SourceCampaign
{
    public enum SourceCampaignStage { Idle, Score, Tower, Success, Failed }

    [DisallowMultipleComponent]
    public sealed class SourceCampaignSceneSession : MonoBehaviour
    {
        [SerializeField] private string levelId, sourceRevision;
        [SerializeField] private List<RuntimeCollectibleBody> objectives = new List<RuntimeCollectibleBody>();
        [SerializeField] private RuntimeCollectibleBody objectiveTower;
        [SerializeField] private GameObject presentationRoot, gameplayChrome, towerShade, crownIcon, pausePanel, resultPanel, rewardsPanel;
        [SerializeField] private UnityEngine.UI.Text levelText, timerText, scoreText, sizeText, objectiveText, resultText;
        [SerializeField] private UnityEngine.UI.Image scoreFill;
        [SerializeField] private UnityEngine.UI.Image towerAnnouncementImage;
        [SerializeField] private Sprite[] towerAnnouncementFrames;
        [SerializeField] private UnityEngine.UI.Image nextMapPreview, successConfetti;
        [SerializeField] private UnityEngine.UI.Image[] nextMapDots;
        [SerializeField] private UnityEngine.UI.Text nextMapProgressText;
        [SerializeField] private Sprite[] successConfettiFrames;
        [SerializeField] private UnityEngine.UI.Button pauseButton, resumeButton, restartButton, continueButton, claimButton, nextButton, homeButton;
        private PolarityArenaSession session;
        private GameplayHudPresenter legacyHud;
        private List<RuntimeCollectibleBody> runtimeObjectives;
        private readonly HashSet<string> captured = new HashSet<string>(StringComparer.Ordinal);
        private bool running;
        private bool rewardsVisible;
        private float towerAnnouncementStarted;
        private float successStartedUnscaled;
        private string runId;
        public string LevelId => levelId;
        public string SourceRevision => sourceRevision;
        public IReadOnlyList<RuntimeCollectibleBody> Objectives => runtimeObjectives ?? objectives;
        public PolarityArenaSession Session => session;
        public RuntimeCollectibleBody ObjectiveTower => objectiveTower;
        public SourceCampaignStage Stage { get; private set; }
        public float RemainingSeconds { get; private set; }
        public int Points => session == null ? 0 : session.ScoreHalfUnits / 2;
        public int SizeIndex => session == null ? 1 : GrowthCurve.LevelFor(session.ScoreHalfUnits, GrowthProfileId.SourceCampaign);
        public int CapturedObjectiveCount => captured.Count;
        public bool IsObjectiveCaptured(RuntimeCollectibleBody body) => body != null && captured.Contains(body.StableInstanceId);
        public bool RewardClaimed { get; private set; }
        public bool RewardsVisible => rewardsVisible && Stage == SourceCampaignStage.Success;
        public bool CompletionSaved { get; private set; }
        public string StorageError { get; private set; } = "";
        public string RunId => runId;

        public void Configure(string id, string revision, List<RuntimeCollectibleBody> bodies, RuntimeCollectibleBody tower)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Source composition must be saved before play.");
            levelId = id; sourceRevision = revision;
            objectives = new List<RuntimeCollectibleBody>(bodies);
            objectiveTower = tower;
        }

        public void ValidateOrThrow()
        {
            if (!SourceCampaignCatalog.IsLevel(levelId) || sourceRevision != SourceCampaignCatalog.Revision ||
                objectives == null || objectives.Count == 0 || objectives.Any(b => b == null) ||
                objectives.Select(b => b.StableInstanceId).Distinct().Count() != objectives.Count ||
                levelId == "L001" && (objectiveTower == null || !objectives.Contains(objectiveTower)))
                throw new InvalidOperationException("Source campaign identity/objective roster is incomplete.");
            if (Application.isPlaying && (session == null || Objectives.Any(b => !session.CollectibleBodies.Contains(b))))
                throw new InvalidOperationException("Source objectives must belong to the real physical session.");
            if (presentationRoot == null || timerText == null || scoreText == null || sizeText == null ||
                gameplayChrome == null || towerShade == null || crownIcon == null || pausePanel == null || resultPanel == null ||
                rewardsPanel == null || continueButton == null || claimButton == null || nextButton == null ||
                towerAnnouncementImage == null || towerAnnouncementFrames == null || towerAnnouncementFrames.Length != 12 ||
                towerAnnouncementFrames.Any(frame => frame == null) || nextMapPreview == null || nextMapPreview.sprite == null ||
                nextMapProgressText == null || nextMapDots == null || nextMapDots.Length != 15 || nextMapDots.Any(dot => dot == null) ||
                successConfetti == null || successConfettiFrames == null || successConfettiFrames.Length != 12 ||
                successConfettiFrames.Any(frame => frame == null))
                throw new InvalidOperationException("Source campaign saved presentation is missing.");
        }

        private void Awake()
        {
            pauseButton.onClick.AddListener(() => session?.Pause());
            resumeButton.onClick.AddListener(() => session?.Resume());
            restartButton.onClick.AddListener(RestartRun);
            continueButton.onClick.AddListener(() => ContinueToRewards());
            claimButton.onClick.AddListener(() => { if (ClaimReward()) GoNext(); });
            nextButton.onClick.AddListener(() => GoNext());
            homeButton.onClick.AddListener(() => Find<GhostBattle.GhostBattleFlowController>().ReturnHomeFromResult());
            presentationRoot.SetActive(false);
        }

        public void Install()
        {
            var baseScene = SceneManager.GetSceneByPath(CityMapSceneCatalog.DowntownScenePath);
            if (!baseScene.IsValid() || !baseScene.isLoaded)
                throw new InvalidOperationException("Source layer requires the unchanged Downtown scene.");
            var native = baseScene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<PolarityArenaSession>(true)).Single();
            var groups = gameObject.scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<ArenaMicroScene>(true)).ToArray();
            native.RegisterSourceCampaignContent(this, objectives, groups);
        }

        public void BindRuntime(PolarityArenaSession native)
        {
            if (session != null || native == null) throw new InvalidOperationException("Source layer is already bound.");
            session = native;
            // Moving vehicles and carried cargo remain governed by the native traffic systems.
            runtimeObjectives = session.CollectibleBodies.Where(b =>
                b.GetComponent<LivingTrafficAgent>() == null && b.GetComponent<CargoTruck>() == null &&
                b.CargoCarrier == null).ToList();
            legacyHud = Find<GameplayHudPresenter>();
            session.ScoreCommitted += OnCapture;
            session.SessionRestarted += OnRestart;
            session.PresentationStateChanged += OnPresentation;
        }

        private void OnDestroy()
        {
            if (session == null) return;
            session.ScoreCommitted -= OnCapture;
            session.SessionRestarted -= OnRestart;
            session.PresentationStateChanged -= OnPresentation;
        }

        public void BeginRun()
        {
            if (session == null) throw new InvalidOperationException("Source layer has not been installed.");
            if (!SourceCampaignCatalog.Unlocked(levelId)) { StorageError = "LEVEL_LOCKED"; return; }
            running = true;
            legacyHud?.SetSourceCampaignPresentation(true);
            session.enabled = true;
            session.RestartSession();
            presentationRoot.SetActive(true);
            Refresh();
        }

        public void CancelRun()
        {
            running = false;
            legacyHud?.SetSourceCampaignPresentation(false);
            Stage = SourceCampaignStage.Idle;
            if (presentationRoot != null) presentationRoot.SetActive(false);
        }

        public void RestartRun()
        {
            if (!running) return;
            session.RestartSession();
        }

        private void OnRestart()
        {
            if (!running) return;
            captured.Clear();
            runId = "source-" + Guid.NewGuid().ToString("N");
            RemainingSeconds = SourceCampaignCatalog.Duration(levelId);
            Stage = SourceCampaignStage.Score;
            RewardClaimed = CompletionSaved = false;
            rewardsVisible = false;
            towerAnnouncementStarted = -1f;
            StorageError = "";
            pausePanel.SetActive(false);
            resultPanel.SetActive(false);
            rewardsPanel.SetActive(false);
            Refresh();
        }

        private void OnPresentation(ArenaPresentationState state)
        {
            if (running) pausePanel.SetActive(state == ArenaPresentationState.Paused);
        }

        private void Update()
        {
            if (!running) return;
            if ((Stage == SourceCampaignStage.Score || Stage == SourceCampaignStage.Tower) && session.GameplaySimulationActive)
            {
                RemainingSeconds = Mathf.Max(0f, RemainingSeconds - Time.deltaTime);
                if (RemainingSeconds <= 0f)
                {
                    Stage = SourceCampaignStage.Failed;
                    session.EndExternalMatch(true);
                }
            }
            // Frontend route owner keeps its existing mobile controls; only legacy gameplay chrome is hidden.
            legacyHud?.SetGameplayHudSuppressed(true);
            Refresh();
        }

        private void OnCapture(RuntimeCollectibleBody body, int halfUnits)
        {
            if (!running || Stage != SourceCampaignStage.Score && Stage != SourceCampaignStage.Tower) return;
            if (Objectives.Contains(body)) captured.Add(body.StableInstanceId);
            var towerWasOpen = Stage == SourceCampaignStage.Tower;
            if (levelId == "L001")
            {
                if (Stage == SourceCampaignStage.Score && Points >= 500)
                {
                    Stage = SourceCampaignStage.Tower;
                    towerAnnouncementStarted = RemainingSeconds;
                }
                if (towerWasOpen && body == objectiveTower) Complete();
            }
            else if (SourceCampaignCatalog.GoalPoints(levelId) > 0)
            {
                if (Points >= SourceCampaignCatalog.GoalPoints(levelId)) Complete();
            }
            else if (captured.Count == Objectives.Count) Complete();
            Refresh();
        }

        private void Complete()
        {
            Stage = SourceCampaignStage.Success;
            successStartedUnscaled = Time.unscaledTime;
            CompletionSaved = SaveProgress(false);
            session.EndExternalMatch(false);
        }

        public bool ContinueToRewards()
        {
            if (Stage != SourceCampaignStage.Success) return false;
            rewardsVisible = true;
            Refresh();
            return true;
        }

        public bool ClaimReward()
        {
            if (Stage != SourceCampaignStage.Success || !rewardsVisible) return false;
            if (RewardClaimed) return true;
            if (!CompletionSaved) CompletionSaved = SaveProgress(false);
            if (!CompletionSaved || !SaveProgress(true)) return false;
            RewardClaimed = true;
            Refresh();
            return true;
        }

        private bool SaveProgress(bool claim)
        {
            var current = PlayerProfileService.Profile;
            var next = PlayerProfileModel.Copy(current);
            var progress = next.campaign;
            var ordinal = SourceCampaignCatalog.Ordinal(levelId);
            if (ordinal > progress.highestUnlockedLevel) { StorageError = "LEVEL_LOCKED"; return false; }
            var records = progress.levelRecords.ToList();
            var record = records.Find(r => r.levelId == levelId);
            if (record == null) { record = new CampaignLevelProgress { levelId = levelId }; records.Add(record); }
            record.cleared = true;
            record.bestScoreHU = Math.Max(record.bestScoreHU, session.ScoreHalfUnits);
            record.bestRemainingMs = Math.Max(record.bestRemainingMs, Mathf.RoundToInt(RemainingSeconds * 1000f));
            progress.levelRecords = records.OrderBy(r => r.levelId, StringComparer.Ordinal).ToArray();
            progress.highestUnlockedLevel = Math.Max(progress.highestUnlockedLevel, ordinal + 1);
            var transactionId = "source-clear:" + runId;
            if (claim && !progress.claimedTransactionIds.Contains(transactionId))
            {
                if (progress.transactions.Length >= CampaignProfileModel.MaxTransactions || progress.coins > int.MaxValue - 200)
                { StorageError = "TRANSACTION_LEDGER_FULL_OR_OVERFLOW"; return false; }
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var last = progress.transactions.LastOrDefault();
                var created = last == null ? now : Math.Max(now, last.createdAt + 1);
                var tx = new CampaignCoinTransaction
                {
                    id = transactionId, transactionType = "SOURCE_CLEAR", sourceRunId = runId, levelId = levelId,
                    balanceBefore = progress.coins, delta = 200, balanceAfter = progress.coins + 200,
                    state = CampaignProfileModel.CommittedState, createdAt = created
                };
                progress.transactions = progress.transactions.Concat(new[] { tx }).ToArray();
                progress.claimedTransactionIds = progress.claimedTransactionIds.Concat(new[] { transactionId }).OrderBy(v => v, StringComparer.Ordinal).ToArray();
                progress.coins += 200;
            }
            var status = PlayerProfileService.TryCommitCampaignProfile(current, next, transactionId, out var reason);
            StorageError = reason;
            return status == CampaignProfileCommitStatus.Committed;
        }

        public bool GoNext()
        {
            if (Stage != SourceCampaignStage.Success || !RewardClaimed) return false;
            var next = SourceCampaignCatalog.Next(levelId);
            if (next == null) { Find<GhostBattle.GhostBattleFlowController>().ReturnHomeFromResult(); return true; }
            return Find<CityMapCatalogController>().StartSourceCampaignLevel(next);
        }

        private T Find<T>() where T : Component => (session != null ? session.gameObject.scene : gameObject.scene).GetRootGameObjects()
            .SelectMany(r => r.GetComponentsInChildren<T>(true)).FirstOrDefault();

        private void Refresh()
        {
            if (levelText == null) return;
            levelText.text = "LEVEL " + SourceCampaignCatalog.Ordinal(levelId);
            var seconds = Mathf.CeilToInt(RemainingSeconds);
            timerText.text = (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
            var goal = SourceCampaignCatalog.GoalPoints(levelId);
            var progress = goal > 0 ? Mathf.Clamp01(Points / (float)goal) : captured.Count / (float)Math.Max(1, Objectives.Count);
            scoreText.text = goal > 0 ? Math.Min(Points, goal) + "/" + goal + (Points >= goal ? " ✓" : "")
                : (progress * 100f).ToString("0.0") + "%";
            scoreFill.fillAmount = progress;
            sizeText.text = "Size " + SizeIndex;
            // The source is present at t106 and absent at t104/t108. Three seconds and
            // the authored twelve-frame glow loop are reconstruction inputs, not measured timing.
            var announcementElapsed = towerAnnouncementStarted - RemainingSeconds;
            var towerAnnouncement = Stage == SourceCampaignStage.Tower && announcementElapsed < 3f;
            var introduction = Stage == SourceCampaignStage.Score && SourceCampaignCatalog.Duration(levelId) - RemainingSeconds < 5f;
            gameplayChrome.SetActive(!towerAnnouncement && (Stage == SourceCampaignStage.Score || Stage == SourceCampaignStage.Tower));
            towerShade.SetActive(towerAnnouncement);
            towerAnnouncementImage.gameObject.SetActive(towerAnnouncement);
            if (towerAnnouncement)
                towerAnnouncementImage.sprite = towerAnnouncementFrames[Mathf.FloorToInt(Mathf.Max(0f, announcementElapsed) * 12f) % towerAnnouncementFrames.Length];
            crownIcon.SetActive(false);
            objectiveText.transform.parent.gameObject.SetActive(introduction);
            objectiveText.text = goal > 0
                ? "<color=#15F728>Eat everything</color> until you get <color=#15F728>" + goal + " points!</color>"
                : "<color=#15F728>Eat everything</color> to win the level!";
            objectiveText.fontSize = 20;
            objectiveText.color = Color.white;
            var objectiveRect = (RectTransform)objectiveText.transform.parent;
            objectiveRect.sizeDelta = new Vector2(430,95);
            objectiveRect.anchorMin = objectiveRect.anchorMax = new Vector2(.475f,.695f);
            objectiveText.transform.parent.GetComponent<UnityEngine.UI.Image>().color = new Color32(20,20,27,215);
            resultPanel.SetActive(Stage == SourceCampaignStage.Failed || Stage == SourceCampaignStage.Success && !rewardsVisible);
            rewardsPanel.SetActive(Stage == SourceCampaignStage.Success && rewardsVisible);
            resultText.text = Stage == SourceCampaignStage.Success ? "LEVEL SUCCEED" : "TIME IS UP";
            if (!string.IsNullOrEmpty(StorageError)) resultText.text += "\nSave: " + StorageError;
            nextMapPreview.transform.parent.gameObject.SetActive(Stage == SourceCampaignStage.Success);
            successConfetti.gameObject.SetActive(Stage == SourceCampaignStage.Success && !rewardsVisible);
            if (Stage == SourceCampaignStage.Success)
            {
                // U13 t195 shows a fifteen-win preview. Only the five authored Source
                // levels are playable in this slice; this does not create/unlock map 15.
                var cleared = PlayerProfileService.Profile.campaign.levelRecords.Count(record =>
                    record.cleared && SourceCampaignCatalog.IsLevel(record.levelId));
                nextMapProgressText.text = "<color=#65F700>" + cleared + "</color><color=#8A49FA>/15</color>";
                for (var dot = 0; dot < nextMapDots.Length; dot++)
                    nextMapDots[dot].color = dot < cleared ? new Color32(91,244,0,255) : new Color32(128,67,255,255);
                successConfetti.sprite = successConfettiFrames[Mathf.FloorToInt(
                    Mathf.Max(0f, Time.unscaledTime - successStartedUnscaled) * 12f) % successConfettiFrames.Length];
            }
            claimButton.gameObject.SetActive(Stage == SourceCampaignStage.Success && !RewardClaimed);
            nextButton.gameObject.SetActive(Stage == SourceCampaignStage.Success && RewardClaimed);
            continueButton.gameObject.SetActive(Stage == SourceCampaignStage.Success);
            homeButton.gameObject.SetActive(Stage == SourceCampaignStage.Failed);
            pauseButton.interactable = Stage == SourceCampaignStage.Score || Stage == SourceCampaignStage.Tower;
            if (session != null && session.GameplayCamera != null && running)
            {
                var canvas = presentationRoot.GetComponent<Canvas>();
                var screen = session.GameplayCamera.WorldToScreenPoint(session.AperturePosition);
                RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)presentationRoot.transform,
                    screen, canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, out var local);
                var projectedDiameter = session.VisibleOpeningDiameter * session.GameplayCamera.pixelHeight /
                    (2f * session.GameplayCamera.orthographicSize);
                ((RectTransform)sizeText.transform.parent).anchoredPosition = local + Vector2.down *
                    (Mathf.Clamp(projectedDiameter * .3f + 12f, 27f, 100f) / Mathf.Max(.01f, canvas.scaleFactor));
            }
        }

#if UNITY_EDITOR
        public void CreateSavedPresentation(Canvas existingCanvas)
        {
            if (Application.isPlaying || presentationRoot != null) throw new InvalidOperationException("Presentation authoring is one-time editor work.");
            presentationRoot = new GameObject("SourceCampaignCanvas", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
            SceneManager.MoveGameObjectToScene(presentationRoot, gameObject.scene);
            var canvas = presentationRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 80;
            var scaler = presentationRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720); scaler.matchWidthOrHeight = .5f;
            var canvasRoot = presentationRoot.transform;
            towerShade = Box("TowerShade", canvasRoot, new Vector2(.5f,.5f), new Vector2(1280,720), new Color32(8,1,54,175));
            Stretch(towerShade.transform);
            gameplayChrome = Box("SourceGameplayChrome", canvasRoot, new Vector2(.5f,.5f), new Vector2(1280,720), Color.clear);
            Stretch(gameplayChrome.transform);
            var root = gameplayChrome.transform;
            levelText = Label("Level", root, new Vector2(.052f,.966f), new Vector2(72,24), 14, Color.white, new Color32(81,81,81,235));
            timerText = Label("Clock", root, new Vector2(.48f,.966f), new Vector2(62,24), 16, Color.white, new Color32(15,13,27,235));
            Label("ClockDot", root, new Vector2(.447f,.966f), new Vector2(35,35), 26, new Color32(30,242,5,255), Color.clear).text = "●";
            Label("ScoreHeading", root, new Vector2(.475f,.91f), new Vector2(110,27), 20, Color.white, Color.clear).text = "SCORE";
            scoreText = Label("Score", root, new Vector2(.475f,.88f), new Vector2(360,25), 17, Color.white, new Color32(22,20,34,200));
            scoreText.alignment = TextAnchor.MiddleRight;
            var fillObject = Box("ScoreFill", scoreText.transform.parent, new Vector2(.5f,.5f), new Vector2(350,17), new Color32(98,203,246,200));
            fillObject.transform.SetAsFirstSibling();
            scoreFill = fillObject.GetComponent<UnityEngine.UI.Image>(); scoreFill.type = UnityEngine.UI.Image.Type.Filled; scoreFill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            scoreFill.fillAmount = 0;
            sizeText = Label("Size", root, new Vector2(.5f,.5f), new Vector2(85,24), 14, Color.white, new Color32(14,15,30,255));
            objectiveText = Label("Objective", root, new Vector2(.475f,.695f), new Vector2(430,95), 20, Color.white, new Color32(20,20,27,215));
            objectiveText.supportRichText = true;
            crownIcon = SpriteImage("Crown", objectiveText.transform.parent, new Vector2(.5f,1.05f), new Vector2(110,100),
                "Assets/PolarityBrawl/Art/SourceCampaign/U13Ui/crown.png");
            pauseButton = Button("Pause", root, new Vector2(.974f,.966f), new Vector2(35,30), "II");
            pauseButton.GetComponentInChildren<UnityEngine.UI.Text>().fontSize = 18;
            towerAnnouncementFrames = Enumerable.Range(1, 12).Select(frame =>
                UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/PolarityBrawl/Art/SourceCampaign/U13Announcement/frame_" + frame.ToString("00") + ".png")).ToArray();
            if (towerAnnouncementFrames.Any(frame => frame == null))
                throw new InvalidOperationException("Import all twelve authored announcement frames before scene authoring.");
            towerAnnouncementImage = SpriteImage("TowerAnnouncement", canvasRoot, new Vector2(.48f,.55f), new Vector2(512,384),
                "Assets/PolarityBrawl/Art/SourceCampaign/U13Announcement/frame_01.png").GetComponent<UnityEngine.UI.Image>();
            pausePanel = Box("SourcePause", canvasRoot, new Vector2(.5f,.5f), new Vector2(430,330), new Color32(27,30,56,245));
            Label("Title", pausePanel.transform, new Vector2(.5f,.85f), new Vector2(320,50), 36, Color.white, Color.clear).text = "PAUSE";
            resumeButton = Button("Resume", pausePanel.transform, new Vector2(.5f,.57f), new Vector2(290,56), "RESUME");
            restartButton = Button("Restart", pausePanel.transform, new Vector2(.5f,.32f), new Vector2(290,56), "RESTART");
            resultPanel = Box("SourceResult", canvasRoot, new Vector2(.5f,.5f), new Vector2(1280,720), new Color32(0,3,51,235));
            Stretch(resultPanel.transform);
            resultText = Label("Result", resultPanel.transform, new Vector2(.475f,.88f), new Vector2(430,65), 32, Color.white, Color.clear);
            resultText.font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/PolarityBrawl/Art/ThirdParty/GoogleFonts/RobotoCondensed/RobotoCondensed-Black.ttf");
            if (resultText.font == null) throw new InvalidOperationException("Existing licensed result font is missing.");
            resultText.fontStyle = FontStyle.Normal;
            var resultOutline = resultText.gameObject.AddComponent<UnityEngine.UI.Outline>();
            resultOutline.effectColor = Color.black; resultOutline.effectDistance = new Vector2(1.3f,-1.3f);
            var previewRoot = Box("NextMapPreview", resultPanel.transform, new Vector2(.475f,.5f), new Vector2(430,365), Color.clear);
            var previewTitle = Label("NextMapTitle", previewRoot.transform, new Vector2(.5f,.95f), new Vector2(260,45), 29, Color.white, Color.clear);
            previewTitle.text = "NEXT MAP"; previewTitle.font = resultText.font; previewTitle.fontStyle = FontStyle.Normal;
            const string circlePath = "Assets/PolarityBrawl/Art/Project/UI/WarmPaper/Components/PB_UI_WarmCircle64.png";
            var previewRing = SpriteImage("PreviewRing", previewRoot.transform, new Vector2(.5f,.42f), new Vector2(410,320), circlePath);
            previewRing.GetComponent<UnityEngine.UI.Image>().color = new Color32(17,52,71,255);
            var previewHole = SpriteImage("PreviewHole", previewRoot.transform, new Vector2(.5f,.42f), new Vector2(355,270), circlePath);
            previewHole.GetComponent<UnityEngine.UI.Image>().color = Color.black;
            nextMapPreview = SpriteImage("Island", previewRoot.transform, new Vector2(.5f,.64f), new Vector2(186,186),
                "Assets/PolarityBrawl/Art/SourceCampaign/U13Success/next_map_island.png").GetComponent<UnityEngine.UI.Image>();
            if (nextMapPreview.sprite == null) throw new InvalidOperationException("Import the authored island preview before scene authoring.");
            nextMapDots = new UnityEngine.UI.Image[15];
            for (var dot = 0; dot < nextMapDots.Length; dot++)
            {
                var angle = Mathf.Lerp(180f, 360f, dot / 14f) * Mathf.Deg2Rad;
                var marker = SpriteImage("MapProgressDot" + dot.ToString("00"), previewRoot.transform, new Vector2(.5f,.5f), new Vector2(10,10), circlePath);
                ((RectTransform)marker.transform).anchoredPosition = new Vector2(Mathf.Cos(angle) * 96f, Mathf.Sin(angle) * 41f - 22f);
                nextMapDots[dot] = marker.GetComponent<UnityEngine.UI.Image>();
            }
            nextMapProgressText = Label("NextMapProgress", previewRoot.transform, new Vector2(.5f,.25f), new Vector2(150,40), 28, Color.white, Color.clear);
            nextMapProgressText.font = resultText.font; nextMapProgressText.fontStyle = FontStyle.Normal;
            nextMapProgressText.text = "0/15";
            var mapCaption = Label("NextMapCaption", previewRoot.transform, new Vector2(.5f,.095f), new Vector2(200,57), 17,
                new Color32(128,67,255,255), Color.white);
            mapCaption.text = "Unlock a new map by\nwinning levels!";
            mapCaption.font = resultText.font; mapCaption.fontStyle = FontStyle.Normal;
            successConfettiFrames = Enumerable.Range(1, 12).Select(frame =>
                UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/PolarityBrawl/Art/SourceCampaign/U13Success/confetti_" + frame.ToString("00") + ".png")).ToArray();
            if (successConfettiFrames.Any(frame => frame == null))
                throw new InvalidOperationException("Import all twelve authored success confetti frames before scene authoring.");
            successConfetti = SpriteImage("SuccessConfetti", resultPanel.transform, new Vector2(.5f,.5f), new Vector2(1280,720),
                "Assets/PolarityBrawl/Art/SourceCampaign/U13Success/confetti_01.png").GetComponent<UnityEngine.UI.Image>();
            Stretch(successConfetti.transform);
            continueButton = Button("Continue", resultPanel.transform, new Vector2(.475f,.18f), new Vector2(225,55), "CONTINUE");
            homeButton = Button("Home", resultPanel.transform, new Vector2(.93f,.05f), new Vector2(100,30), "HOME");
            homeButton.GetComponentInChildren<UnityEngine.UI.Text>().fontSize = 18;
            rewardsPanel = Box("SourceRewards", canvasRoot, new Vector2(.5f,.5f), new Vector2(1280,720), new Color32(74,38,186,255));
            Stretch(rewardsPanel.transform);
            Label("Title", rewardsPanel.transform, new Vector2(.475f,.91f), new Vector2(245,72), 26, Color.white, new Color32(247,113,37,255)).text = "GAME\nREWARDS";
            var card = Box("RewardCard", rewardsPanel.transform, new Vector2(.475f,.54f), new Vector2(235,130), new Color32(238,233,255,255));
            Label("RewardCaption", card.transform, new Vector2(.5f,.87f), new Vector2(220,20), 12, new Color32(34,31,64,255), Color.clear).text = "LEVEL COMPLETED";
            var coinFrame = Box("CoinFrame", card.transform, new Vector2(.5f,.51f), new Vector2(60,56), new Color32(30,158,244,255));
            SpriteImage("Coins", coinFrame.transform, new Vector2(.5f,.5f), new Vector2(52,50),
                "Assets/PolarityBrawl/Art/SourceCampaign/U13Ui/coins.png");
            Label("Amount", card.transform, new Vector2(.5f,.16f), new Vector2(100,25), 19, new Color32(34,31,64,255), Color.clear).text = "200";
            claimButton = Button("Claim", rewardsPanel.transform, new Vector2(.475f,.20f), new Vector2(225,55), "CLAIM");
            nextButton = Button("Next", rewardsPanel.transform, new Vector2(.475f,.20f), new Vector2(225,55), "CONTINUE");
            pausePanel.SetActive(false); resultPanel.SetActive(false); rewardsPanel.SetActive(false);
            RemainingSeconds = SourceCampaignCatalog.Duration(levelId);
            Refresh();
            presentationRoot.SetActive(false);
        }

        private static GameObject Box(string name, Transform parent, Vector2 anchor, Vector2 size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = anchor; rect.pivot = new Vector2(.5f,.5f); rect.sizeDelta = size; rect.anchoredPosition = Vector2.zero;
            var image = go.GetComponent<UnityEngine.UI.Image>(); image.color = color;
            image.raycastTarget = false;
            image.sprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>("Assets/PolarityBrawl/Art/Project/UI/PB_UI_Rounded64.png");
            image.type = UnityEngine.UI.Image.Type.Sliced;
            return go;
        }
        private static void Stretch(Transform transform)
        {
            var rect = (RectTransform)transform;
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            transform.GetComponent<UnityEngine.UI.Image>().sprite = null;
        }
        private static GameObject SpriteImage(string name, Transform parent, Vector2 anchor, Vector2 size, string path)
        {
            var go = Box(name, parent, anchor, size, Color.white);
            var image = go.GetComponent<UnityEngine.UI.Image>();
            image.sprite = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (image.sprite == null) throw new InvalidOperationException("Source UI sprite not imported: " + path);
            image.type = UnityEngine.UI.Image.Type.Simple; image.preserveAspect = true; image.raycastTarget = false;
            return go;
        }
        private static UnityEngine.UI.Text Label(string name, Transform parent, Vector2 anchor, Vector2 size, int fontSize, Color ink, Color paper)
        {
            var box = Box(name, parent, anchor, size, paper);
            var go = new GameObject("Text", typeof(RectTransform), typeof(UnityEngine.UI.Text)); go.transform.SetParent(box.transform, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = new Vector2(6,2); rect.offsetMax = new Vector2(-6,-2);
            var text = go.GetComponent<UnityEngine.UI.Text>(); text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold; text.alignment = TextAnchor.MiddleCenter; text.color = ink; text.raycastTarget = false;
            return text;
        }
        private static UnityEngine.UI.Button Button(string name, Transform parent, Vector2 anchor, Vector2 size, string value)
        {
            var text = Label(name, parent, anchor, size, 25, Color.white, new Color32(0,232,0,255)); text.text = value;
            text.font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/PolarityBrawl/Art/ThirdParty/GoogleFonts/RobotoCondensed/RobotoCondensed-Black.ttf");
            if (text.font == null) throw new InvalidOperationException("Existing licensed button font is missing.");
            text.fontStyle = FontStyle.Normal;
            var outline = text.gameObject.AddComponent<UnityEngine.UI.Outline>();
            outline.effectColor = Color.black; outline.effectDistance = new Vector2(1.3f,-1.3f);
            text.transform.parent.GetComponent<UnityEngine.UI.Image>().raycastTarget = true;
            return text.transform.parent.gameObject.AddComponent<UnityEngine.UI.Button>();
        }
#endif
    }
}
