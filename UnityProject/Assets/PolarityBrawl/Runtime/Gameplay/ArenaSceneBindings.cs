using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class ArenaSceneBindings : MonoBehaviour
    {
        public Camera gameplayCamera;
        public Light sun;
        public Transform arenaSupport;
        public Collider supportCollider;
        public Transform curb;
        public Transform lagoonApron;
        public Transform aperture;
        public PolarityArenaSession session;
        public ApertureContactModifier contactModifier;
        public ArenaFollowCamera followCamera;
        public GameplayHudPresenter hud;
        public MobileControlSurface mobileControls;
        public Canvas canvas;
        public EventSystem eventSystem;
        public Transform ferrisWheel;
        public Transform controlFeedbackRoot;
        public List<Transform> scenicClusters = new List<Transform>();
        public List<RuntimeCollectibleBody> collectibleBodies = new List<RuntimeCollectibleBody>();

        public void ValidateOrThrow()
        {
            if (gameplayCamera == null || !gameplayCamera.orthographic)
                throw new InvalidOperationException("RC gameplay camera is missing or not orthographic.");
            if (sun == null || sun.type != LightType.Directional)
                throw new InvalidOperationException("RC directional sun is missing.");
            if (arenaSupport == null || supportCollider == null || curb == null || lagoonApron == null)
                throw new InvalidOperationException("RC arena support/curb/apron bindings are incomplete.");
            if (aperture == null || session == null || contactModifier == null || followCamera == null)
                throw new InvalidOperationException("RC gameplay bindings are incomplete.");
            followCamera.ValidateOrThrow();
            if (hud == null || mobileControls == null || canvas == null || eventSystem == null)
                throw new InvalidOperationException("RC saved HUD/EventSystem bindings are incomplete.");
            if (controlFeedbackRoot == null || session.ControlFeedbackRoot != controlFeedbackRoot)
                throw new InvalidOperationException("RC saved control feedback binding is incomplete.");
            var workshopMap = session.GetComponent<Workshop.WorkshopMapContract>() != null;
            var sourceMap = session.GrowthProfile == GrowthProfileId.SourceCampaign;
            if (scenicClusters == null || scenicClusters.Exists(cluster => cluster == null) || (!workshopMap && (scenicClusters.Count == 0 ||
                (!sourceMap && session.GrowthProfile != GrowthProfileId.GrandDistricts && (ferrisWheel == null || scenicClusters.Count != 26)))))
                throw new InvalidOperationException("RC requires one saved focal collectible and all 26 production replenishment groups.");
            var expectedBodyCount = session.ExpectedSavedBodyCount;
            if (collectibleBodies == null || collectibleBodies.Count != expectedBodyCount)
                throw new InvalidOperationException(
                    $"RC must bind exactly {expectedBodyCount} bodies in this context; found {collectibleBodies?.Count ?? 0}.");
            session.ValidateOrThrow();
            if (session.GrowthProfile != GrowthProfileId.Classic)
            {
                var remainingBodies = new HashSet<RuntimeCollectibleBody>(session.CollectibleBodies);
                foreach (var body in collectibleBodies)
                    if (body == null || !remainingBodies.Remove(body))
                        throw new InvalidOperationException("City bindings and session must reference the same unique bodies.");
                if (remainingBodies.Count != 0)
                    throw new InvalidOperationException("City bindings omit a saved session body.");
            }
        }
    }
}
