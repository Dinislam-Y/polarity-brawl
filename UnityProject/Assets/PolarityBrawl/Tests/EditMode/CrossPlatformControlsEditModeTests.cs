using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class CrossPlatformControlsEditModeTests
    {
        private const string HudPrefabPath = "Assets/PolarityBrawl/Prefabs/UI/PB_UI_GameplayHUD.prefab";
        private const string ScenePath = "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";

        [Test]
        public void TurboReserve_ProvidesExactlyFourSeconds_AndRequiresReleaseAfterExhaustion()
        {
            var turbo = new TurboReserve();
            Assert.That(turbo.Normalized, Is.EqualTo(1f));
            turbo.Tick(3.99f, true, true, true);
            Assert.That(turbo.IsActive, Is.True);
            Assert.That(turbo.RemainingSeconds, Is.EqualTo(0.01f).Within(0.0001f));

            turbo.Tick(0.01f, true, true, true);
            Assert.That(turbo.IsActive, Is.False);
            Assert.That(turbo.IsExhausted, Is.True);
            Assert.That(turbo.RequiresReleaseToRearm, Is.True);
            turbo.Tick(TurboReserve.ExhaustedRecoverySeconds, true, false, true);
            Assert.That(turbo.Normalized, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(turbo.IsActive, Is.False,
                "Holding through an empty tank must not create an automatic four/five-second boost cycle.");
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.AwaitingRelease),
                "Centering the held control is not a physical release and may not rearm turbo.");
            turbo.Tick(0f, true, true, true);
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.AwaitingRelease));

            turbo.Tick(0f, false, false, true);
            turbo.Tick(0f, true, true, true);
            Assert.That(turbo.IsActive, Is.True);
            Assert.That(TurboReserve.SpeedMultiplier, Is.EqualTo(1.65f));
        }

        [Test]
        public void TurboReserve_PartialReleaseStopsImmediately_AndHalfTankReturnsInTwoPointSevenFiveSeconds()
        {
            var turbo = new TurboReserve();
            turbo.Tick(2f, true, true, true);
            Assert.That(turbo.Normalized, Is.EqualTo(0.5f).Within(0.0001f));

            turbo.Tick(0f, false, false, true);
            Assert.That(turbo.IsActive, Is.False, "Release must stop turbo without a duration tail.");
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.RechargeDelay));
            turbo.Tick(0.74f, false, false, true);
            Assert.That(turbo.Normalized, Is.EqualTo(0.5f).Within(0.0001f));
            turbo.Tick(0.01f, false, false, true);
            turbo.Tick(1.99f, false, false, true);
            Assert.That(turbo.Normalized, Is.EqualTo(0.9975f).Within(0.0001f));
            turbo.Tick(0.01f, false, false, true);
            Assert.That(turbo.Normalized, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.Ready));
        }

        [Test]
        public void TurboReserve_EmptyTankUnlocksAtQuarterChargeAfterTwoSeconds_AndStillFillsInFive()
        {
            var turbo = new TurboReserve();
            turbo.Tick(TurboReserve.CapacitySeconds, true, true, true);
            turbo.Tick(100f, false, false, false);
            Assert.That(turbo.Normalized, Is.Zero, "Pause/background time must not refill turbo.");

            turbo.Tick(TurboReserve.ExhaustedRestartReadySeconds - 0.01f, false, false, true);
            Assert.That(turbo.IsExhausted, Is.True,
                "The reserve must remain locked below its one-second anti-flicker floor.");
            Assert.That(turbo.Normalized, Is.EqualTo(0.2475f).Within(0.0001f));

            turbo.Tick(0.01f, false, false, true);
            Assert.That(turbo.IsExhausted, Is.False);
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.Recharging));
            Assert.That(turbo.Normalized, Is.EqualTo(TurboReserve.ExhaustedRestartCharge01).Within(0.0001f));
            turbo.Tick(0f, true, true, true);
            Assert.That(turbo.IsActive, Is.True,
                "The recovered one-second slice must be usable without waiting for a full bar.");
            turbo.Tick(TurboReserve.ExhaustedRestartChargeSeconds, true, true, true);
            Assert.That(turbo.IsExhausted, Is.True);

            var fullRecovery = new TurboReserve();
            fullRecovery.Tick(TurboReserve.CapacitySeconds, true, true, true);
            fullRecovery.Tick(TurboReserve.ExhaustedRecoverySeconds, false, false, true);
            Assert.That(fullRecovery.Normalized, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(fullRecovery.Phase, Is.EqualTo(TurboReservePhase.Ready));
        }

        [Test]
        public void TurboReserve_EarlyRepeatHoldWaitsForQuarterCharge_ThenStartsImmediately()
        {
            var turbo = new TurboReserve();
            turbo.Tick(TurboReserve.CapacitySeconds, true, true, true);
            turbo.Tick(0f, false, false, true);
            turbo.Tick(1.5f, false, false, true);
            Assert.That(turbo.Normalized, Is.EqualTo(0.125f).Within(0.0001f));
            Assert.That(turbo.CanBoost, Is.False);

            turbo.Tick(0f, true, true, true);
            Assert.That(turbo.IsActive, Is.False,
                "Pressing early must not bypass the quarter-charge restart floor.");
            turbo.Tick(0.49f, true, true, true);
            Assert.That(turbo.Normalized, Is.EqualTo(0.2475f).Within(0.0001f));
            Assert.That(turbo.IsExhausted, Is.True);
            Assert.That(turbo.IsActive, Is.False);

            turbo.Tick(0.01f, true, true, true);
            Assert.That(turbo.Normalized, Is.EqualTo(TurboReserve.ExhaustedRestartCharge01).Within(0.0001f));
            Assert.That(turbo.IsActive, Is.True,
                "A fresh hold may begin as soon as the minimum recovered slice is available.");
        }

        [Test]
        public void TurboReserve_IneligibleHeldPointerCannotMasqueradeAsPhysicalRelease()
        {
            var turbo = new TurboReserve();
            turbo.Tick(TurboReserve.CapacitySeconds, true, true, true);
            turbo.Tick(TurboReserve.ExhaustedRestartReadySeconds, true, false, true);

            Assert.That(turbo.Normalized, Is.EqualTo(TurboReserve.ExhaustedRestartCharge01).Within(0.0001f));
            Assert.That(turbo.IsExhausted, Is.True);
            Assert.That(turbo.RequiresReleaseToRearm, Is.True);
            Assert.That(turbo.IsActive, Is.False,
                "Leaving the viewport or crossing UI while still held may not count as a release.");

            turbo.Tick(0f, false, false, true);
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.Recharging));
            turbo.Tick(0f, true, true, true);
            Assert.That(turbo.IsActive, Is.True);
        }

        [Test]
        public void TurboReserve_PartialChargeCanBeUsedBeforeItReturnsToFull()
        {
            var turbo = new TurboReserve();
            turbo.Tick(2f, true, true, true);
            turbo.Tick(1.75f, false, false, true);
            Assert.That(turbo.Normalized, Is.EqualTo(0.75f).Within(0.0001f));
            turbo.Tick(0f, true, true, true);
            Assert.That(turbo.IsActive, Is.True);
            Assert.That(turbo.Normalized, Is.EqualTo(0.75f).Within(0.0001f));
        }

        [Test]
        public void TurboReserve_PauseFreezesExistingDelayAndRefillProgress()
        {
            var turbo = new TurboReserve();
            turbo.Tick(1f, true, true, true);
            turbo.Tick(TurboReserve.PartialRechargeDelaySeconds + 0.5f, false, false, true);
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.Recharging));
            Assert.That(turbo.RemainingSeconds, Is.EqualTo(3.5f).Within(0.0001f));

            turbo.Tick(100f, false, false, false);
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.Recharging));
            Assert.That(turbo.RemainingSeconds, Is.EqualTo(3.5f).Within(0.0001f));
            turbo.Tick(0.5f, false, false, true);
            Assert.That(turbo.Phase, Is.EqualTo(TurboReservePhase.Ready));
            Assert.That(turbo.Normalized, Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void HoldBoost_RequiresIntentAndMeaningfulPressureRange_AndFiresOncePerContact()
        {
            var gesture = new ContactBoostGesture();
            gesture.Begin();
            Assert.That(gesture.Tick(0.40f, 0.19f, 1f, 1f), Is.False);
            Assert.That(gesture.HoldProgress01, Is.Zero);
            Assert.That(gesture.Tick(0.49f, 0.80f, 1f, 1f), Is.False,
                "Unsupported pressure=max=1 must not become a fast-path boost.");
            Assert.That(gesture.Tick(0.01f, 0.80f, 1f, 1f), Is.True);
            Assert.That(gesture.Tick(1f, 1f, 1f, 1f), Is.False, "Only one boost is allowed per contact.");

            gesture.Reset();
            gesture.Begin();
            Assert.That(gesture.Tick(0.049f, 1f, 4f, 6f), Is.False);
            Assert.That(gesture.PressureProgress01, Is.EqualTo(0.98f).Within(0.001f));
            Assert.That(gesture.Progress01, Is.EqualTo(0.98f).Within(0.001f),
                "Visible progress uses the faster of hold and meaningful-pressure qualification.");
            Assert.That(gesture.Tick(0.002f, 1f, 4f, 6f), Is.True,
                "A real pressure ratio above .65 may use the ~50 ms optional fast path.");
        }

        [Test]
        public void JoystickMath_DeadZoneTravelAndOwnershipAreDeterministic()
        {
            Assert.That(JoystickMath.Evaluate(new Vector2(4.2f, 0f), Vector2.zero), Is.EqualTo(Vector2.zero));
            var right = JoystickMath.Evaluate(new Vector2(30f, 0f), Vector2.zero);
            Assert.That(Vector2.Distance(right, Vector2.right), Is.LessThan(0.0001f));
            Assert.That(JoystickMath.HandleOffset(new Vector2(300f, 0f), Vector2.zero).magnitude,
                Is.EqualTo(30f).Within(0.0001f));

            var ownership = new MobilePointerOwnership();
            Assert.That(ownership.TryClaim(7, MobilePointerRegion.Joystick), Is.True);
            Assert.That(ownership.TryClaim(8, MobilePointerRegion.FreeZone), Is.False);
            Assert.That(ownership.Release(8), Is.False);
            Assert.That(ownership.Release(7), Is.True);
            Assert.That(ownership.PointerId, Is.EqualTo(-1));
            Assert.That(ownership.Region, Is.EqualTo(MobilePointerRegion.None));
        }

        [TestCase(-32.53f, 65.29f, -18.78f, "portrait")]
        [TestCase(-18.78f, 65.29f, -32.53f, "landscape")]
        public void JoystickMath_MapsScreenAxesThroughGroundProjectedCameraBasis(
            float offsetX, float offsetY, float offsetZ, string framing)
        {
            var rotation = Quaternion.LookRotation(-new Vector3(offsetX, offsetY, offsetZ).normalized, Vector3.up);
            var cameraRight = rotation * Vector3.right;
            var cameraUp = rotation * Vector3.up;
            var expectedRight = new Vector2(cameraRight.x, cameraRight.z).normalized;
            var expectedUp = new Vector2(cameraUp.x, cameraUp.z);
            expectedUp = (expectedUp - expectedRight * Vector2.Dot(expectedUp, expectedRight)).normalized;

            var mappedRight = JoystickMath.MapScreenIntentToGround(Vector2.right * 0.73f, cameraRight, cameraUp);
            var mappedUp = JoystickMath.MapScreenIntentToGround(Vector2.up * 0.73f, cameraRight, cameraUp);
            Assert.That(Vector2.Dot(mappedRight.normalized, expectedRight), Is.GreaterThan(0.9999f), framing);
            Assert.That(Vector2.Dot(mappedUp.normalized, expectedUp), Is.GreaterThan(0.9999f), framing);
            Assert.That(mappedRight.magnitude, Is.EqualTo(0.73f).Within(0.0001f), framing);
            Assert.That(mappedUp.magnitude, Is.EqualTo(0.73f).Within(0.0001f), framing);

            var cameraObject = new GameObject("PB_JoystickProjectionTestCamera", typeof(Camera));
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.orthographic = true;
                camera.orthographicSize = framing == "portrait" ? 17.5f : 15f;
                camera.aspect = framing == "portrait" ? 360f / 640f : 640f / 360f;
                camera.transform.SetPositionAndRotation(new Vector3(offsetX, offsetY, offsetZ), rotation);
                var origin = camera.WorldToViewportPoint(Vector3.zero);
                var rightPoint = camera.WorldToViewportPoint(new Vector3(mappedRight.x, 0f, mappedRight.y));
                var upPoint = camera.WorldToViewportPoint(new Vector3(mappedUp.x, 0f, mappedUp.y));
                var rightDisplacement = (Vector2)(rightPoint - origin);
                var upDisplacement = (Vector2)(upPoint - origin);
                Assert.That(rightDisplacement.x, Is.GreaterThan(0f), framing + " screen-right sign");
                Assert.That(Mathf.Abs(rightDisplacement.x),
                    Is.GreaterThan(Mathf.Abs(rightDisplacement.y) * 20f), framing + " screen-right dominance");
                Assert.That(upDisplacement.y, Is.GreaterThan(0f), framing + " screen-up sign");
                Assert.That(Mathf.Abs(upDisplacement.y),
                    Is.GreaterThan(Mathf.Abs(upDisplacement.x) * 20f), framing + " screen-up dominance");
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
            }
        }

        [Test]
        public void PlatformProfile_IsCapabilityBasedAndSupportsSafeOverride()
        {
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.WebGLPlayer, false, true,
                ControlModeOverride.Automatic), Is.True);
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.WebGLPlayer, false, false,
                ControlModeOverride.Automatic), Is.False);
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.WebGLPlayer, true, false,
                ControlModeOverride.Automatic), Is.False,
                "A WebGL desktop must not inherit ambiguous Application.isMobilePlatform/touch state.");
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.OSXPlayer, true, false,
                ControlModeOverride.Automatic), Is.True);
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.IPhonePlayer, false, false,
                ControlModeOverride.Automatic), Is.True);
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.Android, false, false,
                ControlModeOverride.Automatic), Is.True);
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.WindowsPlayer, false, false,
                ControlModeOverride.ForceMobile), Is.True);
            Assert.That(ControlPlatformProfile.ShouldUseMobile(RuntimePlatform.Android, true, true,
                ControlModeOverride.ForceDesktop), Is.False);
        }

        [Test]
        public void SavedHudPrefab_HasProjectOwnedFixedLeftJoystickUnderSafeArea()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HudPrefabPath);
            Assert.That(prefab, Is.Not.Null);
            var hud = prefab.GetComponent<GameplayHudPresenter>();
            var controls = prefab.GetComponentInChildren<MobileControlSurface>(true);
            Assert.That(controls, Is.Not.Null);
            Assert.That(hud.MobileControls, Is.SameAs(controls));
            Assert.That(controls.transform.parent.name, Is.EqualTo("MobileControlsRoot"));
            Assert.That(controls.transform.parent.parent.name, Is.EqualTo("SafeAreaRoot"));
            Assert.That(controls.gameObject.activeInHierarchy, Is.False, "Desktop/default saved preview must hide joystick.");
            Assert.That(Vector2.Distance(controls.JoystickTouchTarget.sizeDelta, Vector2.one * 160f), Is.LessThan(0.001f));
            Assert.That(Vector2.Distance(controls.JoystickBase.sizeDelta, Vector2.one * 112f), Is.LessThan(0.001f));
            Assert.That(Vector2.Distance(controls.JoystickHandle.sizeDelta, Vector2.one * 48f), Is.LessThan(0.001f));
            Assert.That(Vector2.Distance(controls.HoldProgressRing.rectTransform.sizeDelta, Vector2.one * 124f), Is.LessThan(0.001f));
            Assert.That(Vector2.Distance(controls.ContactProgressRing.rectTransform.sizeDelta, Vector2.one * 124f), Is.LessThan(0.001f));
            Assert.That(Vector2.Distance(controls.JoystickTouchTarget.anchoredPosition, new Vector2(88f, 88f)), Is.LessThan(0.001f));
            Assert.That(controls.HoldProgressRing.type, Is.EqualTo(Image.Type.Filled));
            Assert.That(controls.HoldProgressRing.fillMethod, Is.EqualTo(Image.FillMethod.Radial360));
            Assert.That(controls.HoldProgressRing.raycastTarget, Is.False);
            Assert.That(controls.ContactProgressRing.raycastTarget, Is.False);
            Assert.That(controls.ContactProgressRing.transform.parent.name, Is.EqualTo("MobileControlsRoot"));
            Assert.That(controls.transform.parent.GetComponent<Graphic>(), Is.Null,
                "MobileControlsRoot must not be a fullscreen raycast panel.");
            Assert.That(controls.GetComponentsInChildren<Text>(true), Is.Empty,
                "Joystick feedback is visual/radial only and has no text/resource rail.");

            Assert.That(hud.TurboIndicatorRoot, Is.Not.Null);
            Assert.That(hud.TurboIndicatorRoot.parent.name, Is.EqualTo("ScoreCapsule"),
                "The turbo meter is saved under the score capsule; runtime LayoutTurbo places it in capsule-relative coordinates.");
            Assert.That(hud.TurboIndicatorRoot.transform.IsChildOf(controls.transform.parent.parent),
                Is.True, "The turbo meter stays inside the shared safe-area hierarchy.");
            Assert.That(hud.TurboIndicatorRoot.transform.IsChildOf(controls.transform.parent), Is.False,
                "The shared turbo meter must not disappear with mobile-only controls.");
            Assert.That(hud.TurboFill, Is.Not.Null);
            Assert.That(hud.TurboFill.type, Is.EqualTo(Image.Type.Filled));
            Assert.That(hud.TurboFill.fillMethod, Is.EqualTo(Image.FillMethod.Horizontal));
            Assert.That(hud.TurboFill.raycastTarget, Is.False);
            Assert.That(hud.TurboTrack.raycastTarget, Is.False);
            Assert.That(hud.TurboIcon.raycastTarget, Is.False);
            Assert.That(hud.TurboIndicatorCanvasGroup.blocksRaycasts, Is.False);
            // The saved size is an authoring placeholder: ApplyWarmAppBarLayout/LayoutTurbo re-place
            // the meter in capsule-relative coordinates every responsive pass.
        }

        [Test]
        public void HomeModeSelector_SoloCopyIsHonestAboutTheTimer()
        {
            Assert.That(HomeModeSelector.SoloDescription(false),
                Is.EqualTo("Timed solo run — absorb and grow"));
            Assert.That(HomeModeSelector.SoloDescription(true),
                Is.EqualTo("Соло с таймером — поглощай и расти"));
            Assert.That(HomeModeSelector.SoloDescription(false), Does.Not.Contain("No timer"));
            Assert.That(HomeModeSelector.SoloDescription(true), Does.Not.Contain("Без таймера"));
            Assert.That(PolarityBrawl.Core.Match.MatchRules.SoloDurationSeconds, Is.EqualTo(600f),
                "Solo is the owner-locked 10:00 timed run; the copy must never deny the timer.");
        }

        [Test]
        public void SavedScene_HasNonScaledChevronAndAllocationFreeWindBindings()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true))
                .Single();
            bindings.ValidateOrThrow();
            var feedback = bindings.controlFeedbackRoot;
            Assert.That(feedback, Is.Not.Null);
            Assert.That(feedback.parent, Is.SameAs(bindings.aperture));
            Assert.That(feedback.parent.Find("Visual"), Is.Not.Null);
            Assert.That(feedback.localScale, Is.EqualTo(Vector3.one));
            Assert.That(bindings.aperture.GetComponentsInChildren<Transform>(true)
                .Any(transform => transform.name == "MoveIntentArc_25deg"), Is.False);
            Assert.That(feedback.Find("ChevronUnderlay").localScale, Is.EqualTo(Vector3.one * 1.08f));
            var chevronRenderer = feedback.Find("DirectionalChevron").GetComponent<MeshRenderer>();
            var chevronMesh = feedback.Find("DirectionalChevron").GetComponent<MeshFilter>().sharedMesh;
            Assert.That(chevronMesh, Is.Not.Null);
            Assert.That(chevronMesh.bounds.size.x, Is.InRange(0.56f, 0.62f));
            Assert.That(chevronMesh.bounds.size.z, Is.InRange(0.56f, 0.62f));
            var chevronColor = chevronRenderer.sharedMaterial.GetColor("_BaseColor");
            Assert.That(Mathf.Max(chevronColor.r, chevronColor.g, chevronColor.b) -
                        Mathf.Min(chevronColor.r, chevronColor.g, chevronColor.b), Is.LessThan(0.04f));
            Assert.That(chevronColor.a, Is.InRange(0.50f, 0.58f));

            var particles = bindings.session.WindBoostParticles;
            Assert.That(particles, Is.Not.Null);
            Assert.That(particles.main.playOnAwake, Is.False);
            Assert.That(particles.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.World));
            Assert.That(particles.main.maxParticles, Is.EqualTo(20));
            Assert.That(particles.emission.rateOverTime.constant, Is.EqualTo(24f).Within(0.001f));
            Assert.That(particles.collision.enabled, Is.False);
            Assert.That(particles.trails.enabled, Is.False);
            Assert.That(particles.transform.localPosition.z,
                Is.EqualTo(-(GrowthCurve.BaseDiameter * 0.5f + 0.22f)).Within(0.001f));
            Assert.That(particles.main.startSize.constantMin, Is.EqualTo(0.15f).Within(0.001f));
            Assert.That(particles.main.startSize.constantMax, Is.EqualTo(0.23f).Within(0.001f));
            var particleRenderer = particles.GetComponent<ParticleSystemRenderer>();
            Assert.That(particleRenderer.renderMode, Is.EqualTo(ParticleSystemRenderMode.Stretch));
            Assert.That(particleRenderer.lengthScale, Is.EqualTo(0.09f).Within(0.001f));
            Assert.That(particleRenderer.velocityScale, Is.EqualTo(0.03f).Within(0.001f));
            Assert.That(bindings.mobileControls, Is.SameAs(bindings.hud.MobileControls));
        }

        [TestCase(640, 360)]
        [TestCase(844, 390)]
        public void LandscapeHud_PreservesCssSizedActionsAndReadableLabels(int width, int height)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var hud = bindings.hud;
            // Approved presentations reparent saved prefab-instance children; EditMode forbids
            // that engine call and logs it. The layout math still runs — only the logs are noise.
            LogAssert.ignoreFailingMessages = true;
            try
            {
                hud.ApplyResponsiveMetrics(width, height);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
            var scale = GameplayHudPresenter.ExpectedCanvasScale(width, height);
            foreach (var button in new[]
                     {
                         hud.PauseButton, hud.ResumeButton, hud.ReviewResultButton,
                         hud.SettingsButton, hud.ExitToMenuButton, hud.SettingsBackButton,
                         hud.ResultRestartButton, hud.ResultResumeButton
                     })
            {
                var rect = EffectiveHitRect(button);
                Assert.That(rect.rect.width * scale, Is.GreaterThanOrEqualTo(44f), button.name + " hit width");
                Assert.That(rect.rect.height * scale, Is.GreaterThanOrEqualTo(44f), button.name + " hit height");
                if (rect != (RectTransform)button.transform)
                    AssertHitWithinViewport(button, scale, width, height);
                var label = button.GetComponentInChildren<Text>(true);
                if (label != null && label.enabled)
                    Assert.That(label.fontSize * scale, Is.GreaterThanOrEqualTo(11.5f), button.name + " label");
            }
            var volumeRect = EffectiveHitRect(hud.MasterVolumeSlider);
            Assert.That(volumeRect.rect.width * scale, Is.GreaterThanOrEqualTo(44f), "MasterVolumeControl hit width");
            Assert.That(volumeRect.rect.height * scale, Is.GreaterThanOrEqualTo(44f), "MasterVolumeControl hit height");
            AssertHitWithinViewport(hud.MasterVolumeSlider, scale, width, height);
            Assert.That(hud.ScoreLabel.fontSize * scale, Is.GreaterThanOrEqualTo(11.5f));
            Assert.That(hud.LevelValue.resizeTextMinSize * scale, Is.GreaterThanOrEqualTo(11.5f));
        }

        [TestCase(390, 844)]
        [TestCase(1024, 1366)]
        public void FriendlyPauseMenu_PortraitBreakpointsKeepApprovedHitFloorAndCopy(int width, int height)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var bindings = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ArenaSceneBindings>(true)).Single();
            var hud = bindings.hud;

            LogAssert.ignoreFailingMessages = true;
            try
            {
                hud.ApplyResponsiveMetrics(width, height);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            var contentRoot = (RectTransform)hud.PauseMenuView.transform.parent;
            Assert.That(contentRoot.anchorMin, Is.EqualTo(Vector2.zero),
                "The approved modal stretches over the safe area, it is not a fixed card.");
            Assert.That(contentRoot.anchorMax, Is.EqualTo(Vector2.one),
                "The approved modal stretches over the safe area, it is not a fixed card.");

            var presentation = hud.GetComponent<ApprovedModalPresentation>();
            Assert.That(presentation, Is.Not.Null, "The approved modal presentation must be applied.");
            var scale = GameplayHudPresenter.ExpectedCanvasScale(width, height);
            foreach (var control in new Selectable[]
                     {
                         hud.ResumeButton, hud.SettingsButton, hud.ExitToMenuButton,
                         hud.SettingsBackButton, hud.MuteButton, presentation.CloseButton,
                         presentation.RussianButton, presentation.EnglishButton, hud.MasterVolumeSlider
                     })
            {
                var hit = EffectiveHitRect(control);
                Assert.That(hit.rect.width * scale, Is.GreaterThanOrEqualTo(44f), control.name + " hit width");
                Assert.That(hit.rect.height * scale, Is.GreaterThanOrEqualTo(44f), control.name + " hit height");
                AssertHitWithinViewport(control, scale, width, height);
            }

            var variant = ApprovedUiLayout.Select(width, height, "en");
            AssertApprovedCopy(hud.PauseMenuView.transform, variant, "pause-title");
            AssertApprovedCopy(hud.PauseMenuView.transform, variant, "pause-resume-label");
            AssertApprovedCopy(hud.PauseMenuView.transform, variant, "pause-settings-label");
            AssertApprovedCopy(hud.PauseMenuView.transform, variant, "pause-home-label");
            AssertApprovedCopy(hud.SettingsPanel.transform, variant, "settings-title");
            AssertApprovedCopy(hud.SettingsPanel.transform, variant, "settings-done-label");
        }

        private static RectTransform EffectiveHitRect(Component control)
        {
            var hit = control.GetComponentsInChildren<RectTransform>(true)
                .FirstOrDefault(t => t.name == ApprovedModalPresentation.HitAreaName);
            return hit != null ? hit : (RectTransform)control.transform;
        }

        // Modal controls keep a (0,1) pivot on the stretched layer: anchoredPosition is the
        // design-space top-left in canvas units, so the css-space hit bounds derive directly.
        private static void AssertHitWithinViewport(Component control, float cssScale, int width, int height)
        {
            var owner = (RectTransform)control.transform;
            var hit = EffectiveHitRect(control);
            var centerCss = new Vector2(owner.anchoredPosition.x + owner.rect.width * .5f,
                -owner.anchoredPosition.y + owner.rect.height * .5f) * cssScale;
            var half = new Vector2(hit.rect.width, hit.rect.height) * .5f * cssScale;
            Assert.That(centerCss.x - half.x, Is.GreaterThanOrEqualTo(-0.5f), control.name + " hit left");
            Assert.That(centerCss.x + half.x, Is.LessThanOrEqualTo(width + 0.5f), control.name + " hit right");
            Assert.That(centerCss.y - half.y, Is.GreaterThanOrEqualTo(-0.5f), control.name + " hit top");
            Assert.That(centerCss.y + half.y, Is.LessThanOrEqualTo(height + 0.5f), control.name + " hit bottom");
        }

        private static void AssertApprovedCopy(Transform scope, ApprovedUiLayout.Variant variant, string id)
        {
            var label = scope.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)
                .FirstOrDefault(t => t.name == id);
            Assert.That(label, Is.Not.Null, id + " approved label is missing.");
            var expected = variant.Text(id)?.text;
            Assert.That(expected, Is.Not.Null, id + " copy is missing from the selected variant.");
            Assert.That(label.text, Is.EqualTo(expected), id + " copy mismatch.");
        }
    }
}
