using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using PolarityBrawl.Runtime.GhostBattle;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

namespace PolarityBrawl.Runtime
{
    /// <summary>Presentation and launch-local identity for the saved first-page Home prefab.</summary>
    [DisallowMultipleComponent]
    public sealed class HomeSurfaceView : MonoBehaviour
    {
        public RectTransform Content;
        public CanvasGroup ContentGroup;
        public TMP_InputField NameInput;
        public UnityEngine.UI.Button SettingsButton;
        public UnityEngine.UI.Button StartButton;
        public UnityEngine.UI.Button AppearanceButton;
        public UnityEngine.UI.Button ArenaButton;
        public TMP_Text Notice;

        private HomeModeSelector modeSelector;
        private FrontendFlowController router;
        private GameplayHudPresenter hud;
        private UiLocalizationController locale;
        private GhostBattleFlowController ghost;
        private PolarityArenaSession session;
        private string confirmedName;
        private bool customName;
        private bool nameConfirmed;
        private int sessionWins;
        private bool bound;
        private bool inputWasFocused;
        private int inputEndedFrame = -1;
        private float width, height, logicalPerCss = 1f;
        private UnityEngine.UI.Selectable[] focusOrder;

        public string ConfirmedName => confirmedName;
        public bool HasFocusedName => NameInput != null &&
            (NameInput.isFocused || inputWasFocused || inputEndedFrame == Time.frameCount);
        public bool IsPortrait => false;
        public float SessionScore => session == null ? 0 : session.ScoreHalfUnits / 2f;
        public int SessionKills => ghost == null ? 0 : ghost.LocalDefeatCount;

        [Serializable]
        private sealed class SessionState
        {
            public string ConfirmedName;
            public string Draft;
            public bool CustomName;
            public bool NameConfirmed;
            public int Wins;
        }

        public string CaptureSessionState() => JsonUtility.ToJson(new SessionState
        {
            ConfirmedName = confirmedName, Draft = NameInput.text,
            CustomName = customName, NameConfirmed = nameConfirmed, Wins = sessionWins
        });

        public void RestoreSessionState(string serialized)
        {
            if (!bound || string.IsNullOrEmpty(serialized)) return;
            var state = JsonUtility.FromJson<SessionState>(serialized);
            if (state == null || state.ConfirmedName == null || state.Draft == null || state.Wins < 0 ||
                !TryName(state.ConfirmedName, out var normalized) || normalized != state.ConfirmedName)
                throw new ArgumentException("Invalid Home session state.");
            confirmedName = state.ConfirmedName;
            customName = state.CustomName;
            nameConfirmed = state.NameConfirmed;
            sessionWins = state.Wins;
            // Preserve an unfinished draft when restoring the launch-local identity.
            NameInput.SetTextWithoutNotify(state.Draft);
            Refresh();
        }

        public void Bind(FrontendFlowController owner, GameplayHudPresenter presenter,
            PolarityArenaSession arenaSession, GhostBattleFlowController ghostFlow)
        {
            if (bound) return;
            router = owner;
            hud = presenter;
            locale = hud.UiLocalization;
            session = arenaSession;
            ghost = ghostFlow;
            confirmedName = Copy(UiTextKey.HomeDefaultName);
            var savedName = PlayerProfileService.Profile.name;
            if (!string.IsNullOrEmpty(savedName) && TryName(savedName, out var normalized) &&
                normalized == savedName)
            {
                confirmedName = savedName;
                customName = true;
                nameConfirmed = true;
            }
            NameInput.SetTextWithoutNotify(confirmedName);
            NameInput.onEndEdit.AddListener(OnNameEndEdit);
            SettingsButton.onClick.AddListener(owner.OpenHomeSettings);
            PlayerProfileService.Changed += OnProfileChanged;
            if (locale != null) locale.LocaleChanged += Refresh;
            if (ghost != null) ghost.MatchVictoryCommitted += OnVictory;
            modeSelector = GetComponentInChildren<HomeModeSelector>(true);
            modeSelector.Bind(owner, locale);
            focusOrder = new UnityEngine.UI.Selectable[] { SettingsButton, NameInput,
                modeSelector.SoloButton, modeSelector.OpponentsButton, StartButton, AppearanceButton, ArenaButton };
            bound = true;
            Refresh();
        }

        private void OnDestroy()
        {
            PlayerProfileService.Changed -= OnProfileChanged;
            if (locale != null) locale.LocaleChanged -= Refresh;
            if (ghost != null) ghost.MatchVictoryCommitted -= OnVictory;
        }

        // External writes (cloud merge, recovery) own the confirmed identity; an in-flight
        // draft keeps focus ownership and is never stomped mid-edit.
        private void OnProfileChanged(PlayerProfile value)
        {
            if (!bound) return;
            var saved = value?.name;
            if (!string.IsNullOrEmpty(saved) && TryName(saved, out var normalized) &&
                normalized == saved)
            {
                if (customName && nameConfirmed && normalized == confirmedName) return;
                confirmedName = normalized;
                customName = true;
                nameConfirmed = true;
            }
            else
            {
                if (!customName) return;
                confirmedName = Copy(UiTextKey.HomeDefaultName);
                customName = false;
                nameConfirmed = false;
            }
            if (!HasFocusedName) NameInput.SetTextWithoutNotify(confirmedName);
            Refresh();
        }

        private void Update()
        {
            if (!bound || router.Route != FrontendRoute.Home || router.HomeSettingsOpen) return;
            if (Input.GetKeyDown(KeyCode.Tab))
            {
                var available = AvailableFocus();
                if (available.Length > 0 && EventSystem.current != null)
                {
                    var current = Array.FindIndex(available,
                        x => x.gameObject == EventSystem.current.currentSelectedGameObject);
                    var step = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? -1 : 1;
                    EventSystem.current.SetSelectedGameObject(available[(current + step + available.Length) % available.Length].gameObject);
                }
            }
            inputWasFocused = NameInput.isFocused;
        }

        private void OnVictory()
        {
            sessionWins++;
        }

        private string Copy(UiTextKey key)
        {
            if (key == UiTextKey.HomeDefaultName)
                return locale != null && locale.ActiveLocale.StartsWith("ru", StringComparison.OrdinalIgnoreCase)
                    ? "Игрок" : "Player";
            return locale == null ? UiTextCatalog.Get(UiTextCatalog.FallbackLocale, key) : locale.Get(key);
        }

        public void Refresh()
        {
            if (confirmedName != null && !customName)
            {
                var clean = NameInput.text == confirmedName;
                confirmedName = Copy(UiTextKey.HomeDefaultName);
                if (clean) NameInput.SetTextWithoutNotify(confirmedName);
            }
            RefreshSummaries();
            ConfigureNavigation();
            if (width > 0) ApplyLayout(width, height, logicalPerCss);
        }

        public void RefreshSummaries()
        {
            GetComponent<ApprovedHomePresentation>()?.RefreshValues();
        }

        private static string Normalize(string value) => Regex.Replace(value.Trim(), @"\s+", " ");

        private bool TryName(string draft, out string value)
        {
            value = Normalize(draft);
            var count = StringInfo.ParseCombiningCharacters(value).Length;
            if (count < 1 || count > 16) return false;
            foreach (var character in value)
            {
                var category = char.GetUnicodeCategory(character);
                if (!char.IsLetterOrDigit(character) && character != ' ' && character != '-' && character != '_' &&
                    category != UnicodeCategory.NonSpacingMark && category != UnicodeCategory.SpacingCombiningMark)
                    return false;
                if (!NameInput.textComponent.font.HasCharacter(character, true, true)) return false;
            }
            return true;
        }

        private void OnNameEndEdit(string value)
        {
            inputEndedFrame = Time.frameCount;
            inputWasFocused = false;
            if (NameInput.wasCanceled) RevertName();
            else ConfirmName();
        }

        public void ConfirmName()
        {
            if (!TryName(NameInput.text, out var value) || (nameConfirmed && value == confirmedName)) return;
            customName |= value != confirmedName;
            confirmedName = value;
            nameConfirmed = true;
            NameInput.SetTextWithoutNotify(value);
            PlayerProfileService.SetPlayerName(value);
            ConfigureNavigation();
        }

        public void RevertName()
        {
            NameInput.SetTextWithoutNotify(confirmedName);
            ConfigureNavigation();
        }

        public bool HandleBack()
        {
            if (!HasFocusedName && NameInput.text == confirmedName) return false;
            RevertName();
            NameInput.DeactivateInputField();
            return true;
        }

        private UnityEngine.UI.Selectable[] AvailableFocus()
        {
            var available = focusOrder == null
                ? new System.Collections.Generic.List<UnityEngine.UI.Selectable>()
                : focusOrder.Where(x => x.IsActive() && x.IsInteractable()).ToList();
            var reward = GetComponent<ApprovedHomePresentation>()?.RewardButton;
            if (reward != null && reward.IsActive() && reward.interactable) available.Add(reward);
            return available.ToArray();
        }

        public void ConfigureNavigation()
        {
            if (focusOrder == null) return;
            var available = AvailableFocus();
            for (var i = 0; i < available.Length; i++)
            {
                var n = available[i].navigation;
                n.mode = UnityEngine.UI.Navigation.Mode.Explicit;
                n.selectOnUp = n.selectOnLeft = available[(i + available.Length - 1) % available.Length];
                n.selectOnDown = n.selectOnRight = available[(i + 1) % available.Length];
                available[i].navigation = n;
            }
        }

        public void ApplyLayout(float cssWidth, float cssHeight, float unit)
        {
            width = cssWidth; height = cssHeight; logicalPerCss = unit;
            if (!ApprovedHomePresentation.TryApply(this, locale?.ActiveLocale, width, height, unit))
                throw new InvalidOperationException("Approved Home layout is missing.");
            modeSelector?.ApplyLayout(width, height, unit);
            router?.SetApprovedHomeBackdrop(GetComponent<ApprovedHomePresentation>().BackgroundSprite);
            ConfigureNavigation();
        }

        public UnityEngine.UI.Button[] Buttons() => new[]
            { SettingsButton, StartButton, AppearanceButton, ArenaButton };
    }
}
