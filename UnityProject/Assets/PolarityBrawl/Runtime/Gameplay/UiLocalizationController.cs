using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    public enum UiFontRole
    {
        Body = 0,
        Strong = 1,
        Display = 2
    }

    [DisallowMultipleComponent]
    public sealed class UiLocalizationController : MonoBehaviour
    {
        public const string SavedLocaleKey = "PolarityBrawl.Ui.Locale";
        [SerializeField] private GameplayHudPresenter hud;
        [SerializeField] private string startupLocale = UiTextCatalog.FallbackLocale;
        [SerializeField] private UiTextBinding[] staticBindings = Array.Empty<UiTextBinding>();
        [Header("Russian typography")]
        [SerializeField] private Font russianBodyFont;
        [SerializeField] private Font russianStrongFont;
        [SerializeField] private Font russianDisplayFont;

        private IUiLocalizer activeLocalizer;
        private readonly Dictionary<Text, FontSnapshot> originalFonts = new Dictionary<Text, FontSnapshot>();

        private readonly struct FontSnapshot
        {
            public FontSnapshot(Font font, FontStyle style)
            {
                Font = font;
                Style = style;
            }

            public Font Font { get; }
            public FontStyle Style { get; }
        }

        public event Action LocaleChanged;

        public string ActiveLocale => Localizer.Locale;
        public CultureInfo NumberCulture => Localizer.NumberCulture;
        public int StaticBindingCount => staticBindings?.Length ?? 0;
        public IReadOnlyList<UiTextBinding> StaticBindings => staticBindings ?? Array.Empty<UiTextBinding>();
        public Font RussianBodyFont => russianBodyFont;
        public Font RussianStrongFont => russianStrongFont;
        public Font RussianDisplayFont => russianDisplayFont;

        private IUiLocalizer Localizer => activeLocalizer ??= new BuiltInUiLocalizer(startupLocale);

        private void Awake()
        {
            CacheOriginalFonts();
            ApplyPlatformLocale(startupLocale);
        }

        public void Configure(GameplayHudPresenter targetHud, UiTextBinding[] bindings,
            string defaultLocale = UiTextCatalog.FallbackLocale, Font bodyFont = null,
            Font strongFont = null, Font displayFont = null)
        {
            hud = targetHud;
            staticBindings = bindings ?? Array.Empty<UiTextBinding>();
            startupLocale = UiTextCatalog.ResolveLocale(defaultLocale);
            russianBodyFont = bodyFont;
            russianStrongFont = strongFont;
            russianDisplayFont = displayFont;
            originalFonts.Clear();
            CacheOriginalFonts();
            activeLocalizer = new BuiltInUiLocalizer(startupLocale);
            ApplyCurrentLocale();
        }

        public void ApplyPlatformLocale(string requestedLocale)
        {
            // Platform/browser language is a default; an explicit saved menu choice wins.
            var saved = PlayerProfileService.Profile.locale;
            var effective = saved == "ru" || saved == "en" ? saved : requestedLocale;
            SetLocalizer(new BuiltInUiLocalizer(effective));
        }

        public void SetLocale(string requestedLocale)
        {
            SetLocalizer(new BuiltInUiLocalizer(requestedLocale));
            if (Application.isPlaying && (ActiveLocale == "ru" || ActiveLocale == "en"))
                PlayerProfileService.SetLocale(ActiveLocale);
        }

        public void SetLocalizer(IUiLocalizer localizer)
        {
            activeLocalizer = localizer ?? new BuiltInUiLocalizer(UiTextCatalog.FallbackLocale);
            ValidateLocalizerOrThrow(activeLocalizer);
            ApplyCurrentLocale();
        }

        public string Get(UiTextKey key)
        {
            return Localizer.Get(key);
        }

        public string FormatInteger(long value)
        {
            return value.ToString("N0", NumberCulture);
        }

        public string FormatPercent01(float value)
        {
            var wholePercent = Mathf.RoundToInt(Mathf.Clamp01(value) * 100f)
                .ToString("N0", NumberCulture);
            return string.Equals(ActiveLocale, UiTextCatalog.LongQaLocale, StringComparison.Ordinal)
                ? wholePercent + " %"
                : wholePercent + "%";
        }

        public string FormatLevelShort(long level)
        {
            return string.Format(NumberCulture, Get(UiTextKey.LevelShortFormat), FormatInteger(level));
        }

        public string FormatLevelLong(long level)
        {
            return string.Format(NumberCulture, Get(UiTextKey.LevelLongFormat), FormatInteger(level));
        }

        public string FormatLevelLongText(string levelText)
        {
            return string.Format(NumberCulture, Get(UiTextKey.LevelLongFormat), levelText);
        }

        public bool HasBinding(Text target, UiTextKey key)
        {
            if (target == null || staticBindings == null) return false;
            foreach (var binding in staticBindings)
                if (binding.Target == target && binding.Key == key)
                    return true;
            return false;
        }

        public void ApplyLocalizedFont(Text target, UiFontRole role)
        {
            if (target == null) return;
            if (!originalFonts.TryGetValue(target, out var original))
            {
                original = new FontSnapshot(target.font, target.fontStyle);
                originalFonts.Add(target, original);
            }

            if (!string.Equals(ActiveLocale, UiTextCatalog.RussianLocale, StringComparison.Ordinal))
            {
                target.font = original.Font;
                target.fontStyle = original.Style;
                return;
            }

            var localizedFont = role == UiFontRole.Display
                ? russianDisplayFont
                : role == UiFontRole.Body
                    ? russianBodyFont
                    : russianStrongFont;
            if (localizedFont == null) return;
            target.font = localizedFont;
            target.fontStyle = FontStyle.Normal;
        }

        public void ApplyCurrentLocale()
        {
            if (staticBindings != null)
                foreach (var binding in staticBindings)
                    if (binding.Target != null)
                        binding.Target.text = Get(binding.Key);

            ApplyLocaleFontsToHierarchy();
            hud?.RefreshLocalizedText();
            var pauseMenu = GetComponent<FriendlyPauseMenuController>();
            pauseMenu?.RefreshLocalizedValues();
            LocaleChanged?.Invoke();
        }

        public void ValidateOrThrow()
        {
            UiTextCatalog.ValidateOrThrow();
            if (hud == null || hud.gameObject != gameObject)
                throw new InvalidOperationException("UI localization must reference the saved HUD on the same root.");
            if (staticBindings == null || staticBindings.Length == 0)
                throw new InvalidOperationException("UI localization has no saved static-text bindings.");
            ValidateRussianFontOrThrow(russianBodyFont, "body");
            ValidateRussianFontOrThrow(russianStrongFont, "strong");
            ValidateRussianFontOrThrow(russianDisplayFont, "display");

            var targets = new HashSet<Text>();
            var keys = new HashSet<UiTextKey>();
            foreach (var binding in staticBindings)
            {
                if (binding.Target == null)
                    throw new InvalidOperationException($"UI localization binding for {binding.Key} has no target.");
                if (!binding.Target.transform.IsChildOf(transform))
                    throw new InvalidOperationException(
                        $"UI localization target {binding.Target.name} is outside the HUD hierarchy.");
                if (!targets.Add(binding.Target))
                    throw new InvalidOperationException(
                        $"UI localization target {binding.Target.name} is bound more than once.");
                keys.Add(binding.Key);
            }

            foreach (var requiredKey in UiTextCatalog.RequiredStaticKeys)
                if (!keys.Contains(requiredKey))
                    throw new InvalidOperationException($"UI localization has no saved binding for {requiredKey}.");
            ValidateLocalizerOrThrow(Localizer);
        }

        private void CacheOriginalFonts()
        {
            foreach (var label in GetComponentsInChildren<Text>(true))
                if (label != null && !originalFonts.ContainsKey(label))
                    originalFonts.Add(label, new FontSnapshot(label.font, label.fontStyle));
        }

        private void ApplyLocaleFontsToHierarchy()
        {
            foreach (var label in GetComponentsInChildren<Text>(true))
                ApplyLocalizedFont(label, ResolveFontRole(label));
        }

        private static UiFontRole ResolveFontRole(Text label)
        {
            if (label == null) return UiFontRole.Strong;
            if (label.name == "PausedBody" || label.name == "MenuHint" ||
                label.name == "MatchContextStatus")
                return UiFontRole.Body;
            if (label.name == "ResultTitle" || label.name == "GameTitle" ||
                HasNamedAncestor(label.transform, "PauseTitle") ||
                HasNamedAncestor(label.transform, "SettingsTitle") ||
                HasNamedAncestor(label.transform, "MainMenuTitle"))
                return UiFontRole.Display;
            return UiFontRole.Strong;
        }

        private static bool HasNamedAncestor(Transform transform, string targetName)
        {
            for (var current = transform; current != null; current = current.parent)
                if (string.Equals(current.name, targetName, StringComparison.Ordinal))
                    return true;
            return false;
        }

        private static void ValidateRussianFontOrThrow(Font font, string role)
        {
            if (font == null)
                throw new InvalidOperationException($"Russian UI {role} font is not assigned.");
            foreach (var character in UiTextCatalog.RussianGlyphProbe)
                if (!font.HasCharacter(character))
                    throw new InvalidOperationException(
                        $"Russian UI {role} font '{font.name}' does not contain '{character}'.");
        }

        private static void ValidateLocalizerOrThrow(IUiLocalizer localizer)
        {
            if (localizer == null || string.IsNullOrWhiteSpace(localizer.Locale) ||
                localizer.NumberCulture == null)
                throw new InvalidOperationException("UI localizer metadata is incomplete.");
            foreach (UiTextKey key in Enum.GetValues(typeof(UiTextKey)))
                if (string.IsNullOrWhiteSpace(localizer.Get(key)))
                    throw new InvalidOperationException(
                        $"UI localizer '{localizer.Locale}' has no value for {key}.");
        }
    }
}
