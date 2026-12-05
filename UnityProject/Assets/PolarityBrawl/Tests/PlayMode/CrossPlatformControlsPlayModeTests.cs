using System.Collections;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed class CrossPlatformControlsPlayModeTests
    {
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";

        private PlayerProfile profileBefore;

        private void PrepareCompletedTutorial()
        {
            profileBefore = PlayerProfileModel.Copy(PlayerProfileService.Profile);
            var tutorialDone = PlayerProfileModel.Copy(profileBefore);
            tutorialDone.tutorialCompleted = true;
            PlayerProfileService.ReplaceForTests(tutorialDone);
        }

        [UnityTearDown]
        public IEnumerator RestoreTutorialPreference()
        {
            if (profileBefore != null) PlayerProfileService.ReplaceForTests(profileBefore);
            yield break;
        }

        [UnitySetUp]
        public IEnumerator LoadReleaseCandidateScene()
        {
            PrepareCompletedTutorial();
            Time.timeScale = 1f;
            Application.runInBackground = true;
            yield return SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            yield return null;
            var flow = FrontendFlowController.Active;
            Assert.That(flow, Is.Not.Null);
            Assert.That(Screen.width, Is.GreaterThan(Screen.height),
                "Start the controls fixture in a landscape Game View; Home intentionally blocks portrait starts.");
            // Pin this fixture's authored map through its ordinary catalog action.
            // Fresh Start otherwise loads Grand Districts and replaces this flow instance.
            flow.OpenArena();
            var catalog = Object.FindFirstObjectByType<PolarityBrawl.Runtime.CityMaps.CityMapCatalogController>();
            ((UnityEngine.UI.Button)catalog.InitialSelection).onClick.Invoke();
            flow.SetSelectedMode(FrontendMatchMode.Solo);
            flow.BeginStartRequest();
            var deadline = Time.realtimeSinceStartup + 10f;
            while (flow.Route != FrontendRoute.Match && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(flow.Route, Is.EqualTo(FrontendRoute.Match));
            Object.FindFirstObjectByType<ArenaSceneBindings>().session.RestartSession();
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlatformPause_RejectsFreshTouchesImmediately_AndSurvivesHudRefresh()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var session = bindings.session;
            var controls = bindings.mobileControls;
            var platform = bindings.hud.PlatformRuntime;
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceMobile);
            yield return null;
            controls.ApplyLayout(390, 844);
            var point = new Vector2(70f, 120f);
            try
            {
                Assert.That(controls.TryBeginJoystick(301, point, 0f, 0f), Is.True);
                platform.OnPlatformPauseRequested("");
                Assert.That(session.GameplaySimulationActive, Is.False);
                Assert.That(controls.HasPointerOwner, Is.False);
                Assert.That(controls.TryBeginJoystick(302, point, 0f, 0f), Is.False,
                    "Suspension must reject a fresh contact in the same callback, without a frame delay.");
                bindings.hud.SetState(ArenaPresentationState.Playing);
                Assert.That(controls.TryBeginJoystick(303, point, 0f, 0f), Is.False,
                    "A presentation refresh must not bypass the platform suspension.");
                session.Pause();
                platform.OnPlatformResumeRequested("");
                Assert.That(controls.TryBeginJoystick(304, point, 0f, 0f), Is.False,
                    "Platform resume must preserve the separate game pause.");
                session.Resume();
                Assert.That(controls.HasPointerOwner, Is.False);
                Assert.That(controls.TryBeginJoystick(305, point, 0f, 0f), Is.True);
                Assert.That(controls.Intent, Is.EqualTo(Vector2.zero));
            }
            finally
            {
                platform.OnPlatformResumeRequested("");
                session.Resume();
                controls.ResetInput();
            }
        }

        [UnityTest]
        public IEnumerator ForcedProfiles_ShowOnlyMobileJoystick_AndResetPointerOwnership()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var session = bindings.session;
            var controls = bindings.mobileControls;

            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceMobile);
            yield return null;
            Assert.That(session.UsingMobileControls, Is.True);
            Assert.That(controls.transform.parent.gameObject.activeSelf, Is.True);
            controls.ApplyLayout(360, 640);
            Assert.That(controls.TryBeginFreeZone(91, new Vector2(250f, 260f), 1f, 1f), Is.True);
            Assert.That(controls.Intent, Is.EqualTo(Vector2.zero));
            controls.ApplyPointerSample(91, new Vector2(430f, 500f), 1f, 1f);
            Assert.That(controls.Intent.magnitude, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(controls.AdvanceBoostGesture(0.25f), Is.False);
            Assert.That(controls.ContactProgressRing.gameObject.activeSelf, Is.False);
            Assert.That(controls.HoldProgressRing.fillAmount, Is.EqualTo(0.5f).Within(0.001f));
            var ringScreenPosition = RectTransformUtility.WorldToScreenPoint(
                null, controls.HoldProgressRing.rectTransform.position);
            Assert.That(ringScreenPosition.y, Is.LessThan(320f),
                "Floating joystick feedback remains in the lower half while its owner crosses the midpoint.");
            Assert.That(controls.TryBeginFreeZone(92, new Vector2(200f, 200f), 1f, 1f), Is.False);
            Assert.That(controls.ReleaseOwnedPointer(92), Is.False);
            controls.ApplyLayout(640, 360);
            Assert.That(controls.HasPointerOwner, Is.False,
                "Portrait/landscape changes require a fresh contact and may not retain a stale vector.");
            Assert.That(controls.Intent, Is.EqualTo(Vector2.zero));
            Assert.That(controls.PointerId, Is.EqualTo(-1));

            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            yield return null;
            Assert.That(session.UsingMobileControls, Is.False);
            Assert.That(controls.transform.parent.gameObject.activeSelf, Is.False);
        }

        [UnityTest]
        public IEnumerator FloatingJoystick_RequiresFreshLowerHalfContact_AndKeepsItsOwner()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var controls = bindings.mobileControls;
            bindings.session.SetControlModeOverrideForValidation(ControlModeOverride.ForceMobile);
            yield return null;
            controls.ApplyLayout(390, 844);
            Assert.That(controls.TryBeginJoystick(201, new Vector2(195f, 422f), 1f, 1f), Is.False);
            Assert.That(controls.TryBeginJoystick(201, new Vector2(195f, 700f), 1f, 1f), Is.False);
            Assert.That(controls.HasPointerOwner, Is.False);
            Assert.That(controls.TryBeginJoystick(201, new Vector2(195f, 300f), 1f, 1f), Is.True);
            Assert.That(controls.Intent, Is.EqualTo(Vector2.zero));
            Assert.That(controls.TryBeginJoystick(202, new Vector2(80f, 200f), 1f, 1f), Is.False);
            controls.ApplyPointerSample(202, new Vector2(80f, 100f), 1f, 1f);
            Assert.That(controls.Intent, Is.EqualTo(Vector2.zero));
            controls.ApplyPointerSample(201, new Vector2(195f, 600f), 1f, 1f);
            Assert.That(controls.Intent.y, Is.GreaterThan(0.99f));
            Assert.That(controls.ReleaseOwnedPointer(202), Is.False);
            Assert.That(controls.ReleaseOwnedPointer(201), Is.True);
            Assert.That(controls.Intent, Is.EqualTo(Vector2.zero));
            Assert.That(controls.TryBeginJoystick(203, new Vector2(195f, 600f), 1f, 1f), Is.False);
            bindings.session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FloatingJoystickHold_SurvivesSnapshotLayoutPassUntilRender()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var session = bindings.session;
            var hud = bindings.hud;
            var controls = bindings.mobileControls;
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceMobile);
            session.SetMoveIntentOverride(Vector2.up);
            yield return null;
            hud.ApplyResponsiveMetrics(Screen.width, Screen.height);
            yield return null;

            var ownedScreenPoint = new Vector2(Screen.width * 0.72f, Screen.height * 0.38f);
            Assert.That(controls.TryBeginFreeZone(141, ownedScreenPoint, 1f, 1f), Is.True);
            controls.ApplyPointerSample(141, ownedScreenPoint + Vector2.up * 200f, 1f, 1f);
            Assert.That(controls.AdvanceBoostGesture(0.20f), Is.False);
            var fillBeforeFrame = controls.HoldProgressRing.fillAmount;
            var ringScreenBeforeFrame = RectTransformUtility.WorldToScreenPoint(
                null, controls.HoldProgressRing.rectTransform.position);
            var responsivePassesBeforeFrame = hud.ResponsiveLayoutApplyCount;
            var mobileLayoutPassesBeforeFrame = controls.LayoutApplyCount;

            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.That(controls.HasPointerOwner, Is.True);
            Assert.That(controls.PointerRegion, Is.EqualTo(MobilePointerRegion.Joystick));
            Assert.That(controls.HoldProgressRing.gameObject.activeInHierarchy, Is.True,
                "The snapshot/layout pass must not hide live joystick feedback before render.");
            Assert.That(controls.HoldProgressRing.fillAmount, Is.GreaterThanOrEqualTo(fillBeforeFrame),
                "The live hold may advance during the frame, but responsive layout may not clear it.");
            var ringScreenAfterFrame = RectTransformUtility.WorldToScreenPoint(
                null, controls.HoldProgressRing.rectTransform.position);
            Assert.That(Vector2.Distance(ringScreenAfterFrame, ringScreenBeforeFrame), Is.LessThan(1f));
            Assert.That(ringScreenAfterFrame.y, Is.LessThan(Screen.height * 0.5f));
            Assert.That(hud.ResponsiveLayoutApplyCount, Is.EqualTo(responsivePassesBeforeFrame),
                "Publishing an unchanged snapshot frame must stay on the cached responsive-layout path.");
            Assert.That(controls.LayoutApplyCount, Is.EqualTo(mobileLayoutPassesBeforeFrame));

            controls.ResetInput();
            session.ClearMoveIntentOverride();
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            yield return null;
        }

        [Test]
        public void ResponsiveMetrics_UnchangedInputs_AreAllocationFreeAndDoNotTraverseLayoutAgain()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var hud = bindings.hud;
            var controls = bindings.mobileControls;
            var width = Screen.width;
            var height = Screen.height;
            hud.ApplyResponsiveMetrics(width, height);
            for (var i = 0; i < 8; i++) hud.ApplyResponsiveMetrics(width, height);

            var responsivePasses = hud.ResponsiveLayoutApplyCount;
            var mobileLayoutPasses = controls.LayoutApplyCount;
            var allocatedBefore = System.GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 256; i++) hud.ApplyResponsiveMetrics(width, height);
            var allocatedBytes = System.GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            Assert.That(allocatedBytes, Is.Zero,
                "The unchanged responsive-layout fast path must not create per-frame managed garbage.");
            Assert.That(hud.ResponsiveLayoutApplyCount, Is.EqualTo(responsivePasses));
            Assert.That(controls.LayoutApplyCount, Is.EqualTo(mobileLayoutPasses));
        }

        [UnityTest]
        public IEnumerator QualifiedMobileContact_FeedsSharedTurboUntilTheContactIsReleased()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var session = bindings.session;
            var controls = bindings.mobileControls;
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceMobile);
            session.SetMoveIntentOverride(Vector2.right);
            controls.ApplyLayout(360, 640);

            Assert.That(controls.TryBeginFreeZone(511, new Vector2(250f, 280f), 1f, 1f), Is.True);
            controls.ApplyPointerSample(511, new Vector2(450f, 280f), 1f, 1f);
            Assert.That(controls.AdvanceBoostGesture(ContactBoostGesture.HoldSeconds), Is.True);
            Assert.That(controls.BoostRequested, Is.True);
            yield return null;

            Assert.That(session.BoostActive, Is.True);
            Assert.That(session.TurboCharge01, Is.LessThan(1f));
            Assert.That(bindings.hud.TurboPhase, Is.EqualTo(TurboReservePhase.Boosting));

            Assert.That(controls.ReleaseOwnedPointer(511), Is.True);
            yield return null;
            Assert.That(session.BoostActive, Is.False);
            Assert.That(session.TurboPhase, Is.EqualTo(TurboReservePhase.RechargeDelay));

            session.ClearMoveIntentOverride();
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SharedTurboResource_DrivesSavedWindHud_AndPausePreservesCharge()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var session = bindings.session;
            var hud = bindings.hud;
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            session.SetMoveIntentOverride(Vector2.right);

            session.SetTurboRequestForValidation(true);
            session.AdvanceTurboForValidation(1.25f);
            Assert.That(session.BoostActive, Is.True);
            Assert.That(session.CurrentSpeedMultiplier, Is.EqualTo(1.65f).Within(0.0001f));
            Assert.That(session.TurboCharge01, Is.EqualTo(0.6875f).Within(0.0001f));
            Assert.That(hud.TurboFillAmount, Is.EqualTo(session.TurboCharge01).Within(0.0001f));
            Assert.That(hud.TurboPhase, Is.EqualTo(TurboReservePhase.Boosting));
            yield return null;
            Assert.That(session.WindBoostParticles.isPlaying, Is.True);

            var chargeBeforePause = session.TurboCharge01;
            session.Pause();
            Assert.That(session.MoveIntent, Is.EqualTo(Vector2.zero));
            Assert.That(session.BoostActive, Is.False);
            Assert.That(session.TurboCharge01, Is.EqualTo(chargeBeforePause).Within(0.0001f));
            Assert.That(session.CurrentSpeedMultiplier, Is.EqualTo(1f));
            Assert.That(session.WindBoostParticles.isEmitting, Is.False);
            Assert.That(session.WindBoostParticles.particleCount, Is.Zero);
            Assert.That(hud.TurboIndicatorRoot.gameObject.activeSelf, Is.False);
            session.Resume();
            session.SetTurboRequestForValidation(false);
            session.ClearTurboRequestOverrideForValidation();
            session.ClearMoveIntentOverride();
            yield return null;
        }

        [UnityTest]
        public IEnumerator DesktopTurbo_StopsOnReleaseAndBeginsPartialRecoveryWithoutATail()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var session = bindings.session;
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            session.SetMoveIntentOverride(Vector2.right);
            session.SetTurboRequestForValidation(true);
            session.AdvanceTurboForValidation(0.5f);

            Assert.That(session.BoostActive, Is.True);
            Assert.That(session.BoostRemainingSeconds, Is.EqualTo(3.5f).Within(0.0001f));
            Assert.That(session.CurrentSpeedMultiplier, Is.EqualTo(1.65f).Within(0.0001f));
            Assert.That(session.WindBoostParticles.isEmitting, Is.True);

            session.SetTurboRequestForValidation(false);
            Assert.That(session.BoostActive, Is.False);
            Assert.That(session.CurrentSpeedMultiplier, Is.EqualTo(1f));
            Assert.That(session.WindBoostParticles.isEmitting, Is.False);
            Assert.That(session.TurboPhase, Is.EqualTo(TurboReservePhase.RechargeDelay));
            Assert.That(bindings.hud.TurboFillAmount, Is.EqualTo(0.875f).Within(0.0001f));
            session.ClearTurboRequestOverrideForValidation();
            session.ClearMoveIntentOverride();
            yield return null;
        }

        [UnityTest]
        public IEnumerator ExhaustedTurbo_UnlocksAtQuarterChargeAfterTwoSeconds_AndResumesWind()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var session = bindings.session;
            var particles = session.WindBoostParticles;
            session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            session.SetMoveIntentOverride(Vector2.right);
            session.SetTurboRequestForValidation(true);
            session.AdvanceTurboForValidation(TurboReserve.CapacitySeconds);
            Assert.That(session.BoostActive, Is.False);
            Assert.That(session.TurboExhausted, Is.True);
            Assert.That(session.TurboCharge01, Is.Zero);
            Assert.That(bindings.hud.TurboPhase, Is.EqualTo(TurboReservePhase.Exhausted));
            Assert.That(bindings.hud.TurboFill.color,
                Is.EqualTo((Color)GameplayHudPresenter.TurboExhaustedColor));
            Assert.That(particles.isEmitting, Is.False);

            session.SetTurboRequestForValidation(false);
            session.AdvanceTurboForValidation(TurboReserve.ExhaustedRestartReadySeconds - 0.01f);
            Assert.That(session.TurboCharge01, Is.EqualTo(0.2475f).Within(0.0001f));
            Assert.That(session.TurboExhausted, Is.True);
            Assert.That(bindings.hud.TurboPhase, Is.EqualTo(TurboReservePhase.Exhausted));
            Assert.That(bindings.hud.TurboFill.color,
                Is.EqualTo((Color)GameplayHudPresenter.TurboExhaustedColor));

            session.AdvanceTurboForValidation(0.01f);
            Assert.That(session.TurboCharge01,
                Is.EqualTo(TurboReserve.ExhaustedRestartCharge01).Within(0.0001f));
            Assert.That(session.TurboExhausted, Is.False);
            Assert.That(session.TurboPhase, Is.EqualTo(TurboReservePhase.Recharging));
            Assert.That(bindings.hud.TurboPhase, Is.EqualTo(TurboReservePhase.Recharging));
            Assert.That(bindings.hud.TurboFill.color,
                Is.EqualTo((Color)GameplayHudPresenter.TurboRechargeColor));

            session.SetTurboRequestForValidation(true);
            Assert.That(session.BoostActive, Is.True,
                "The recovered quarter tank must be usable without waiting for a full bar.");
            Assert.That(particles.isEmitting, Is.True,
                "The first eligible post-exhaustion request must resume wind emission.");
            session.AdvanceTurboForValidation(0.5f);
            Assert.That(session.TurboCharge01, Is.EqualTo(0.125f).Within(0.0001f));
            session.SetTurboRequestForValidation(false);
            session.ClearTurboRequestOverrideForValidation();
            session.ClearMoveIntentOverride();
            yield return null;
        }

        [UnityTest]
        public IEnumerator FloatingJoystickPressureProgress_PulsesFullOnSuccess()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            bindings.session.SetControlModeOverrideForValidation(ControlModeOverride.ForceMobile);
            yield return null;
            var controls = bindings.mobileControls;
            controls.ApplyLayout(360, 640);
            Assert.That(controls.TryBeginFreeZone(72, new Vector2(250f, 310f), 4f, 6f), Is.True);
            controls.ApplyPointerSample(72, new Vector2(250f, 510f), 4f, 6f);
            Assert.That(controls.AdvanceBoostGesture(0.049f), Is.False);
            Assert.That(controls.HoldProgressRing.fillAmount, Is.EqualTo(0.98f).Within(0.001f));
            Assert.That(controls.AdvanceBoostGesture(0.002f), Is.True);
            Assert.That(controls.BoostRequested, Is.True,
                "A qualified mobile gesture must request shared turbo for the rest of the held contact.");
            Assert.That(controls.DisplayedProgress01, Is.EqualTo(1f));
            Assert.That(controls.HoldProgressRing.fillAmount, Is.EqualTo(1f));
            Assert.That(controls.ContactProgressRing.fillAmount, Is.Zero);

            controls.AdvanceBoostGesture(0.06f);
            Assert.That(controls.HoldProgressRing.fillAmount, Is.EqualTo(1f),
                "Completion feedback must remain full for a perceptible pulse window.");
            controls.SetBoostActive(true);
            Assert.That(controls.BoostVisualActive, Is.True);
            Assert.That(controls.JoystickHandleImage.color,
                Is.EqualTo(Color.white));
            controls.ResetInput();
            Assert.That(controls.BoostRequested, Is.False);
            bindings.session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReferenceJoystick_HasRenderableThinRingAndWhiteHandle()
        {
            var b = Object.FindFirstObjectByType<ArenaSceneBindings>();
            b.session.SetControlModeOverrideForValidation(ControlModeOverride.ForceMobile);
            yield return new WaitForEndOfFrame();
            var c = b.mobileControls;
            Assert.That(c.AppliedBaseCss, Is.EqualTo(Mathf.Min(Screen.safeArea.width, Screen.safeArea.height) * .36f).Within(.05f));
            Assert.That(c.AppliedHandleCss / c.AppliedBaseCss, Is.EqualTo(.42f).Within(.0001f));
            Assert.That(c.AppliedTravelCss, Is.EqualTo((c.AppliedBaseCss - c.AppliedHandleCss) * .5f).Within(.001f));
            Assert.That(c.JoystickBase.GetComponent<UnityEngine.UI.Image>().enabled, Is.False);
            var ring = c.JoystickBase.GetComponentInChildren<JoystickOutline>();
            Assert.That(ring, Is.Not.Null);
            Assert.That(ring.canvasRenderer, Is.Not.Null);
            Assert.That(ring.canvasRenderer.GetMesh().vertexCount, Is.GreaterThan(0));
            Assert.That(ring.color, Is.EqualTo(new Color(1, 1, 1, .35f)));
            Assert.That(c.JoystickHandleImage.color, Is.EqualTo(Color.white));
            Assert.That(c.JoystickHandle.Find("HandleHighlight").gameObject.activeSelf, Is.False);
            b.session.SetControlModeOverrideForValidation(ControlModeOverride.ForceDesktop);
        }

        [Test]
        public void SavedFeedback_IsFixedSizeSiblingAtSupportPlusSeventyTwoMillimetres()
        {
            var bindings = Object.FindFirstObjectByType<ArenaSceneBindings>();
            var feedback = bindings.controlFeedbackRoot;
            var visual = bindings.aperture.GetComponentsInChildren<Transform>(true)
                .Single(transform => transform.name == "Visual");
            Assert.That(feedback.parent, Is.SameAs(visual.parent));
            Assert.That(Vector3.Distance(feedback.localScale, Vector3.one), Is.LessThan(0.0001f));
            Assert.That(feedback.position.y, Is.EqualTo(0.12f).Within(0.001f));
            var underlay = feedback.Find("ChevronUnderlay");
            var chevron = feedback.Find("DirectionalChevron");
            Assert.That(Vector3.Distance(chevron.lossyScale, Vector3.one), Is.LessThan(0.0001f));
            Assert.That(underlay.localPosition.y, Is.EqualTo(0.069f).Within(0.0001f));
            Assert.That(chevron.localPosition.y, Is.EqualTo(0.072f).Within(0.0001f));
            Assert.That(chevron.position.y, Is.EqualTo(0.12f + 0.072f).Within(0.001f));
            Assert.That(bindings.session.WindBoostParticles.transform.localPosition.z,
                Is.EqualTo(-(bindings.session.VisualDiameter * 0.5f + 0.22f)).Within(0.001f));
            Assert.That(chevron.GetComponent<MeshFilter>().sharedMesh.bounds.size.x,
                Is.InRange(0.56f, 0.62f));
            Assert.That(chevron.GetComponent<MeshFilter>().sharedMesh.bounds.size.z,
                Is.InRange(0.56f, 0.62f));
        }
    }
}
