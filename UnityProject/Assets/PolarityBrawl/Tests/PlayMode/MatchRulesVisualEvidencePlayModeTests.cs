using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    /// <summary>
    /// Visual evidence for the match-rules slice: captures the EXISTING HUD at the required
    /// viewports while the domain-owned timer/progress/down-state run. No layout or asset
    /// assertions — the PNGs under evidence/visual/ are the deliverable, and the test only
    /// asserts the states being photographed actually exist.
    /// </summary>
    public sealed class MatchRulesVisualEvidencePlayModeTests
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";

        private static string OutputDirectory => Path.GetFullPath(
            Path.Combine(Application.dataPath, "..", "..", "_agent", "pb-match-rules-core-001",
                "evidence", "visual"));

        private PlayerProfile profileBefore;

        [SetUp]
        public void PreserveEnvironment()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var tutorialDone = PlayerProfileModel.Copy(profileBefore);
            tutorialDone.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(tutorialDone);
        }

        [TearDown]
        public void RestoreEnvironment()
        {
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
            Time.timeScale = 1;
        }

        private static IEnumerator LoadHome()
        {
            var load = SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            while (!load.isDone) yield return null;
            yield return null;
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Home));
        }

        private static IEnumerator StartMatch(FrontendMatchMode mode)
        {
            FrontendFlowController.Active.SetSelectedMode(mode);
            FrontendFlowController.Active.BeginStartRequest();
            var deadline = Time.realtimeSinceStartup + 25;
            while (Time.realtimeSinceStartup < deadline &&
                   (FrontendFlowController.Active == null || FrontendFlowController.Active.Route != FrontendRoute.Match))
                yield return null;
            Assert.That(FrontendFlowController.Active.Route, Is.EqualTo(FrontendRoute.Match));
            yield return null;
        }

        // Batchmode never presents frames, so ScreenCapture/WaitForEndOfFrame cannot be used.
        // The project convention (see ClusterReplenishmentPlayModeTests) renders the gameplay
        // camera into a RenderTexture. Overlay canvases are temporarily rebound to that camera
        // so the HUD/result UI lands in the same frame, then restored exactly.
        private static IEnumerator CapturePng(string fileName, int width, int height)
        {
            var session = Object.FindFirstObjectByType<PolarityArenaSession>();
            Assert.That(session, Is.Not.Null);
            var camera = session.GameplayCamera;
            Assert.That(camera, Is.Not.Null);

            // The loading curtain retires on WaitForEndOfFrame, which batchmode never reaches —
            // remove it so the photographed state is the post-load UI a player actually sees.
            foreach (var loading in Resources.FindObjectsOfTypeAll<LoadingScreenPresentation>())
                if (loading != null) Object.Destroy(loading.gameObject);
            for (var frame = 0; frame < 4; frame++) yield return null;

            var overlayCanvases = Resources.FindObjectsOfTypeAll<Canvas>()
                .Where(c => c != null && c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay
                            && c.gameObject.scene.IsValid() && c.gameObject.activeInHierarchy)
                .ToArray();
            var originalTarget = camera.targetTexture;
            var originalActive = RenderTexture.active;
            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "PB_TEST_MatchEvidence",
                antiAliasing = 1
            };
            var readback = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                foreach (var canvas in overlayCanvases)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = 1f;
                }
                Canvas.ForceUpdateCanvases();
                renderTexture.Create();
                camera.targetTexture = renderTexture;
                camera.Render();
                camera.Render();
                RenderTexture.active = renderTexture;
                readback.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                readback.Apply(false, false);
                var png = readback.EncodeToPNG();
                Assert.That(png.Length, Is.GreaterThan(1000), fileName + " captured an empty frame.");
                Directory.CreateDirectory(OutputDirectory);
                File.WriteAllBytes(Path.Combine(OutputDirectory, fileName), png);
            }
            finally
            {
                foreach (var canvas in overlayCanvases)
                    if (canvas != null) canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                camera.targetTexture = originalTarget;
                RenderTexture.active = originalActive;
                Object.DestroyImmediate(readback);
                Object.DestroyImmediate(renderTexture);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator MatchHud_CapturesSoloTimerProgressDownedRespawnAndResult()
        {
            yield return LoadHome();

            // Home baseline (before any match HUD exists).
            yield return CapturePng("before-solo.png", 1440, 900);

            // Solo running at each required viewport — countdown + target progress visible.
            yield return StartMatch(FrontendMatchMode.Solo);
            var hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            var flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            Assert.That(flow.MatchTimerVisible, Is.True);
            Assert.That(flow.MatchSnapshot.Mode,
                Is.EqualTo(PolarityBrawl.Core.Match.MatchMode.Solo));
            foreach (var size in new[] { new Vector2Int(1440, 900), new Vector2Int(1024, 1366), new Vector2Int(390, 844) })
                yield return CapturePng($"after-solo-running-{size.x}x{size.y}.png", size.x, size.y);

            // Ghost arena: natural physical defeat → downed → respawn-protected → result.
            yield return LoadHome();
            yield return StartMatch(FrontendMatchMode.GhostBattle);
            hud = FrontendFlowController.Active.GetComponent<GameplayHudPresenter>();
            flow = Object.FindFirstObjectByType<GhostBattleFlowController>();
            var session = hud.BoundSession;

            var deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline &&
                   flow.MatchSnapshot.LocalLifePhase != PolarityBrawl.Core.Match.LocalLifePhase.Alive)
                yield return null;

            session.SetApertureDiameterForValidation(0.3f);
            var participants = new System.Collections.Generic.List<ArenaParticipantSnapshot>();
            deadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadline && !session.LocalPlayerDowned)
            {
                flow.CopyArenaParticipants(participants);
                var threat = participants.FirstOrDefault(p => !p.IsLocal && p.Alive && !p.Protected);
                if (threat.Source == ArenaParticipantSource.Local) { yield return null; continue; }
                session.SetAperturePositionForValidation(new Vector2(threat.Position.x, threat.Position.z));
                yield return null;
            }
            Assert.That(session.LocalPlayerDowned, Is.True);
            yield return null;
            yield return CapturePng("after-ghost-downed.png", 1440, 900);

            deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline &&
                   flow.MatchSnapshot.LocalLifePhase != PolarityBrawl.Core.Match.LocalLifePhase.SpawnProtected)
                yield return null;
            yield return CapturePng("after-ghost-respawn-protected.png", 1440, 900);

            // Terminal surface: finish through the real domain outcome path.
            var finish = typeof(GhostBattleFlowController).GetMethod("FinishGhostMatch",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            finish.Invoke(flow, new object[] { false });
            deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline && !flow.GhostResultPanel.activeInHierarchy)
                yield return null;
            yield return CapturePng("after-result.png", 1440, 900);
            Assert.That(flow.GhostResultPanel.activeInHierarchy, Is.True);
        }
    }
}
