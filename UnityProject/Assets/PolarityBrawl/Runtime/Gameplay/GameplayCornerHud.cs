using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    // Keeps the existing route/layout integration; the view is saved in the HUD prefab.
    public sealed class GameplayCornerHud : MonoBehaviour
    {
        private MinimalGameplayHud view;
        private GameplayHudPresenter hud;
        internal UnityEngine.UI.Button HomeButton => hud?.PauseButton;
        public bool HomeVisible => false;

        public void Initialize(GameplayHudPresenter presenter, FrontendFlowController route, GhostBattleFlowController battle)
        {
            hud = presenter;
            view = GetComponentInChildren<MinimalGameplayHud>(true);
            if (view == null) throw new System.InvalidOperationException("Gameplay HUD requires its saved minimal view.");
            presenter.CornerHud = this;
            view.Bind(presenter, route, battle);
            GetComponentInChildren<MatchAwarenessHud>(true)?.Bind(presenter, route, battle);
        }

        internal void ApplyLayout() => view?.Refresh();
        internal void RefreshRoutePresentation() => view?.Refresh();
    }
}
