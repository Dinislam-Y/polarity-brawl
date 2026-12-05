#if UNITY_EDITOR
using System;
using UnityEngine;
namespace PolarityBrawl.Runtime
{
    public sealed partial class FrontendFlowController
    {
        public void WorkshopStartCurrentScene()
        {
            if(!Application.isPlaying||session==null)throw new InvalidOperationException("Workshop requires an initialized scene session.");
            if(homeSettingsOpen)CloseHomeSettings();
            activeCatalog?.Hide();activeCatalog=null;tutorial?.Hide();
            ghostFlow?.CancelForFrontendNavigation();
            capturedStartMode=selectedMode=FrontendMatchMode.Solo;
            transitionGeneration++;currentRunId=nextRunId++;pendingRunId=0;
            session.enabled=true;session.RestartSession();session.SetTutorialBlocked(false);session.SetPlatformSuspended(false);
            // Do not consume rewarded start benefits or edit first-run preferences in a local authoring trial.
            SetRoute(FrontendRoute.Match,"editor-workshop");
            hud.SetGameplayHudSuppressed(false);hud.SetGameplayNavigationVisible(true);hud.MobileControls?.ResetInput();
            ApplyRoutePresentation();hud.ApplyResponsiveMetrics(Screen.width,Screen.height);
        }
    }
}
#endif
