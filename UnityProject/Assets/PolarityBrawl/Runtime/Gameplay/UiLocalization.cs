using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.Runtime
{
    public enum UiTextKey
    {
        Score = 0,
        Paused = 1,
        PauseBody = 2,
        Resume = 3,
        Settings = 4,
        Restart = 5,
        ExitToMenu = 6,
        MasterVolume = 7,
        Back = 8,
        MainMenu = 9,
        GameTitle = 10,
        MainMenuHint = 11,
        Play = 12,
        RoundResult = 13,
        ReviewResult = 14,
        PlayAgain = 15,
        BackToArena = 16,
        LevelShortFormat = 17,
        LevelLongFormat = 18,
        SoundOn = 19,
        SoundMuted = 20,
        QualityPerformance = 21,
        QualityBalanced = 22,
        QualityHigh = 23,
        SoundLabel = 24,
        QualityLabel = 25,
        ChooseMode = 26,
        ModeDescription = 27,
        ModeHint = 28,
        Solo = 29,
        GhostBattle = 30,
        LoadingRivals = 31,
        NetworkFallback = 32,
        Victory = 33,
        Defeat = 34,
        LocalBestFormat = 35,
        MatchTimerFormat = 36,
        MatchStatusFormat = 37,
        ResultSummaryFormat = 38,
        OfflineRivals = 39,
        YandexRivals = 40,
        SavingSession = 41,
        SessionSaved = 42,
        OfflineResultSaved = 43,
        OfflineStatus = 44,
        YandexStatus = 45,
        Home = 46,
        Appearance = 47,
        Arena = 48,
        Mode = 49,
        Start = 50,
        Selected = 51,
        FrontendHomeSubtitle = 52,
        SoloModeDescription = 53,
        GhostModeDescription = 54,
        PreparingMatch = 55,
        PreparingSolo = 56,
        PreparingGhost = 57,
        Cancel = 58,
        PreparationFailed = 59,
        PreparationFailedBody = 60,
        Retry = 61,
        BackToHome = 62,
        AppearanceUnavailable = 63,
        ArenaUnavailable = 64,
        EndRunTitle = 65,
        EndRunBody = 66,
        EndRunConfirm = 67,
        Rivals = 68,
        HomeBestScore = 69,
        HomeSessionWins = 70,
        HomeStartLevel = 71,
        HomeName = 72,
        HomeConfirm = 73,
        HomeRevert = 74,
        HomeDefaultName = 75,
        HomeInvalidName = 76,
        HomeRotate = 77,
        HomeSolo = 78,
        HomeGhost = 79,
        HomeAppearance = 80,
        HomeArena = 81,
        HomeStart = 82,
        HomeSettings = 83,
        RewardStrongerStartArmed = 84,
        RewardUnavailable = 85,
        RewardNotGranted = 86,
        RewardStrongerStartArmedLabel = 87
    }

    public interface IUiLocalizer
    {
        string Locale { get; }
        CultureInfo NumberCulture { get; }
        string Get(UiTextKey key);
    }

    public sealed class BuiltInUiLocalizer : IUiLocalizer
    {
        public BuiltInUiLocalizer(string requestedLocale)
        {
            Locale = UiTextCatalog.ResolveLocale(requestedLocale);
            NumberCulture = UiTextCatalog.NumberCulture(Locale);
        }

        public string Locale { get; }
        public CultureInfo NumberCulture { get; }

        public string Get(UiTextKey key)
        {
            return UiTextCatalog.Get(Locale, key);
        }
    }

    public static class UiTextCatalog
    {
        public const string FallbackLocale = "en";
        public const string RussianLocale = "ru";
        public const string LongQaLocale = "qps-long";
        public const string RussianGlyphProbe =
            "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";

        // Saved legacy Text bindings cover gameplay/results. Ready menu labels are
        // created and localized by ApprovedHome/ModalPresentation at runtime.
        private static readonly UiTextKey[] StaticKeys =
        {
            UiTextKey.Score,
            UiTextKey.RoundResult,
            UiTextKey.ReviewResult,
            UiTextKey.PlayAgain,
            UiTextKey.BackToArena
        };

        private static readonly string[] English =
        {
            "SCORE",
            "PAUSED",
            "Arena motion is on hold",
            "RESUME",
            "SETTINGS",
            "RESTART",
            "EXIT TO MENU",
            "MASTER VOLUME",
            "BACK",
            "MAIN MENU",
            "POLARITY BRAWL",
            "READY FOR ANOTHER ROUND?",
            "PLAY",
            "ROUND RESULT",
            "REVIEW RESULT",
            "PLAY AGAIN",
            "BACK TO ARENA",
            "L{0}",
            "LEVEL {0}",
            "ON",
            "MUTED",
            "PERFORMANCE",
            "BALANCED",
            "HIGH",
            "SOUND",
            "QUALITY",
            "CHOOSE MODE",
            "Keep the full arena, or race recorded rivals in a 90-second battle.",
            "Ghost Battle also works offline.",
            "SOLO",
            "GHOST BATTLE",
            "Loading rival ghosts…",
            "Network unavailable — preparing offline rivals…",
            "VICTORY",
            "DEFEAT",
            "LOCAL BEST  {0}",
            "GHOST BATTLE  {0:00}:{1:00}",
            "YOU {0}  •  {1} RIVALS  •  {2}",
            "YOU  {0}\nTOP GHOST  {1}\n{2}\n{3}",
            "Offline rivals",
            "Yandex rivals",
            "Saving session…",
            "Session saved",
            "Offline result saved locally",
            "OFFLINE",
            "YANDEX",
            "HOME",
            "APPEARANCE",
            "ARENA",
            "MODE",
            "START",
            "SELECTED",
            "Choose a mode and start a new run.",
            "Explore the complete arena at your own pace.",
            "Race recorded rivals for 90 seconds. Available offline.",
            "PREPARING MATCH",
            "Creating a fresh Solo run…",
            "Preparing recorded rivals…",
            "CANCEL",
            "COULD NOT START",
            "The match could not be prepared. Retry or return Home.",
            "RETRY",
            "BACK TO HOME",
            "Appearance unavailable",
            "Arena unavailable",
            "END THIS RUN?",
            "Going Home ends this run.\nThe next Start begins a new run.",
            "END RUN AND GO HOME",
            "RIVALS",
            "BEST SCORE",
            "SESSION WINS",
            "START LEVEL",
            "NAME",
            "CONFIRM",
            "Revert",
            "Player",
            "Use 1–16 letters, digits, spaces, - or _",
            "Rotate your device to play",
            "SOLO",
            "GHOST",
            "APPEARANCE",
            "ARENA",
            "START",
            "SETTINGS",
            "Diameter ×2 armed — it applies to your next Solo run.",
            "Rewarded video is unavailable — Start is always free.",
            "The reward was not granted — try again later.",
            "×2 ARMED\nNEXT SOLO"
        };

        private static readonly string[] Russian =
        {
            "СЧЁТ",
            "ПАУЗА",
            "Игра приостановлена",
            "ПРОДОЛЖИТЬ",
            "НАСТРОЙКИ",
            "НАЧАТЬ ЗАНОВО",
            "ВЫЙТИ В МЕНЮ",
            "ОБЩАЯ ГРОМКОСТЬ",
            "НАЗАД",
            "ГЛАВНОЕ МЕНЮ",
            "POLARITY BRAWL",
            "ГОТОВЫ К НОВОМУ РАУНДУ?",
            "ИГРАТЬ",
            "ИТОГ РАУНДА",
            "ПОКАЗАТЬ ИТОГ",
            "ЕЩЁ РАЗ",
            "ВЕРНУТЬСЯ НА АРЕНУ",
            "УР. {0}",
            "УРОВЕНЬ {0}",
            "ВКЛ.",
            "ВЫКЛ.",
            "БЫСТРО",
            "БАЛАНС",
            "ВЫСОКОЕ",
            "ЗВУК",
            "КАЧЕСТВО",
            "ВЫБЕРИТЕ РЕЖИМ",
            "Исследуйте всю арену или соревнуйтесь с записанными соперниками в 90-секундной битве.",
            "Битва с призраками доступна и без сети.",
            "ОДИНОЧНАЯ ИГРА",
            "БИТВА ПРИЗРАКОВ",
            "Загружаем призраков соперников…",
            "Нет сети — готовим соперников для игры офлайн…",
            "ПОБЕДА",
            "ПОРАЖЕНИЕ",
            "ЛИЧНЫЙ РЕКОРД  {0}",
            "БИТВА ПРИЗРАКОВ  {0:00}:{1:00}",
            "ВЫ: {0}  •  СОПЕРНИКОВ: {1}  •  {2}",
            "ВЫ:  {0}\nЛУЧШИЙ ПРИЗРАК:  {1}\n{2}\n{3}",
            "Офлайн-соперники",
            "Соперники Яндекса",
            "Сохраняем результат…",
            "Результат сохранён",
            "Результат сохранён на устройстве",
            "ОФЛАЙН",
            "ЯНДЕКС",
            "ДОМОЙ",
            "ОБЛИК",
            "АРЕНА",
            "РЕЖИМ",
            "СТАРТ",
            "ВЫБРАНО",
            "Выберите режим и начните новую игру.",
            "Исследуйте всю арену в свободном режиме.",
            "Сразитесь с записанными соперниками за 90 секунд. Доступно без сети.",
            "ПОДГОТОВКА ИГРЫ",
            "Создаём новую одиночную игру…",
            "Готовим записанных соперников…",
            "ОТМЕНА",
            "НЕ УДАЛОСЬ НАЧАТЬ",
            "Игру не удалось подготовить. Повторите попытку или вернитесь домой.",
            "ПОВТОРИТЬ",
            "НАЗАД ДОМОЙ",
            "Внешность пока недоступна",
            "Арена пока недоступна",
            "ЗАВЕРШИТЬ ЭТУ ИГРУ?",
            "Возврат домой завершит текущую игру.\nСледующий старт начнёт новую.",
            "ЗАВЕРШИТЬ И ВЕРНУТЬСЯ ДОМОЙ",
            "СОПЕРНИКИ",
            "ЛУЧШИЙ СЧЁТ",
            "ПОБЕДЫ ЗА СЕССИЮ",
            "УРОВЕНЬ СТАРТА",
            "ИМЯ",
            "ПОДТВЕРДИТЬ",
            "Отменить",
            "ИГРОК",
            "1–16 букв, цифр, пробел, - или _",
            "Поверните устройство горизонтально",
            "СОЛО",
            "ПРИЗРАК",
            "ВНЕШНОСТЬ",
            "АРЕНА",
            "СТАРТ",
            "НАСТРОЙКИ",
            "Диаметр ×2 готов — применится в следующей одиночной игре.",
            "Реклама сейчас недоступна — обычный старт всегда бесплатен.",
            "Награда не выдана — попробуйте позже.",
            "×2 ГОТОВО\nСЛЕДУЮЩАЯ СОЛО"
        };

        // This deterministic pseudo-locale deliberately expands every visible label while keeping
        // the shipped Latin font contract. Its German numeric culture also catches assumptions
        // about comma-only thousands separators without pretending to be a player-facing language.
        private static readonly string[] LongQa =
        {
            "TOTAL SCORE",
            "GAMEPLAY TEMPORARILY PAUSED",
            "Movement is paused while you choose what to do next",
            "CONTINUE PLAYING THIS ROUND",
            "ACCESSIBILITY AND SOUND SETTINGS",
            "RESTART THE CURRENT ROUND",
            "RETURN TO THE MAIN MENU",
            "MASTER AUDIO VOLUME LEVEL",
            "RETURN TO THE PREVIOUS MENU",
            "POLARITY BRAWL MAIN MENU",
            "POLARITY BRAWL",
            "READY TO START ANOTHER MAGNETIC ROUND?",
            "START A NEW ROUND",
            "CURRENT ROUND RESULTS",
            "OPEN THE ROUND RESULTS",
            "PLAY ANOTHER ROUND",
            "RETURN TO THE ARENA",
            "LVL {0}",
            "CURRENT LEVEL NUMBER {0}",
            "OUTPUT ACTIVE",
            "OUTPUT MUTED",
            "PERFORMANCE PROFILE",
            "BALANCED PROFILE",
            "HIGH DETAIL PROFILE",
            "SOUND OUTPUT",
            "VISUAL QUALITY",
            "CHOOSE YOUR GAMEPLAY MODE",
            "Keep the complete arena, or race against recorded rivals in a ninety-second battle.",
            "Ghost Battle remains available when the network is offline.",
            "PLAY THE FULL SOLO ARENA",
            "RACE RECORDED GHOST RIVALS",
            "Loading the recorded rival ghosts…",
            "Network unavailable — preparing the offline rival set…",
            "GHOST BATTLE VICTORY",
            "GHOST BATTLE DEFEAT",
            "LOCAL PERSONAL BEST SCORE  {0}",
            "GHOST BATTLE REMAINING  {0:00}:{1:00}",
            "YOUR SCORE {0}  •  {1} ACTIVE RIVALS  •  {2}",
            "YOUR SCORE  {0}\nHIGHEST GHOST SCORE  {1}\n{2}\n{3}",
            "Offline recorded rivals",
            "Yandex recorded rivals",
            "Saving the completed session…",
            "Completed session saved",
            "Offline result saved on this device",
            "OFFLINE RIVAL SET",
            "YANDEX RIVAL SET",
            "RETURN TO THE PRODUCT HOME SURFACE",
            "OPEN THE PLAYER APPEARANCE CATALOG",
            "OPEN THE PLAYABLE ARENA CATALOG",
            "CURRENT GAMEPLAY MODE SELECTION",
            "START ONE COMPLETELY NEW GAMEPLAY RUN",
            "CURRENTLY SELECTED OPTION",
            "Choose one gameplay mode and start one completely new gameplay run.",
            "Explore the complete free-play arena at your own preferred pace.",
            "Race against recorded rival players for ninety seconds, including offline play.",
            "PREPARING THE NEW GAMEPLAY MATCH",
            "Creating one completely fresh Solo gameplay run…",
            "Preparing the complete recorded-rival opponent set…",
            "CANCEL THIS MATCH PREPARATION",
            "THE NEW MATCH COULD NOT BE STARTED",
            "The selected match could not be prepared. Retry the request or return to the Home surface.",
            "RETRY MATCH PREPARATION",
            "RETURN TO THE HOME SURFACE",
            "Appearance is unavailable",
            "Arena is unavailable",
            "END THE CURRENT GAMEPLAY RUN?",
            "Returning to Home ends the current gameplay run.\nThe next Start creates one completely new run.",
            "END THE CURRENT RUN AND RETURN HOME",
            "ACTIVE RIVALS",
            "LOCAL BEST SCORE",
            "SESSION WINS",
            "INITIAL RUN LEVEL",
            "NAME",
            "CONFIRM NAME",
            "Revert changes",
            "Player",
            "Use 1–16 letters, numbers, spaces, hyphen or underscore",
            "Turn your device to landscape to play",
            "SOLO PLAY",
            "GHOST RIVALS",
            "PLAYER APPEARANCE",
            "PLAY ARENA",
            "START GAME",
            "GAME SETTINGS",
            "The doubled starting diameter is armed — it applies to your very next Solo run.",
            "The rewarded video provider is unavailable — the normal Start is always free.",
            "The advertised reward was not granted — please try again later.",
            "×2 ARMED REWARD\nON THE NEXT SOLO RUN"
        };

        public static IReadOnlyList<UiTextKey> RequiredStaticKeys => StaticKeys;

        public static string ResolveLocale(string requestedLocale)
        {
            if (string.IsNullOrWhiteSpace(requestedLocale)) return FallbackLocale;
            var normalized = requestedLocale.Trim().Replace('_', '-').ToLowerInvariant();
            if (string.Equals(normalized, LongQaLocale, StringComparison.Ordinal)) return LongQaLocale;
            if (string.Equals(normalized, RussianLocale, StringComparison.Ordinal) ||
                normalized.StartsWith(RussianLocale + "-", StringComparison.Ordinal))
                return RussianLocale;
            if (string.Equals(normalized, FallbackLocale, StringComparison.Ordinal) ||
                normalized.StartsWith(FallbackLocale + "-", StringComparison.Ordinal))
                return FallbackLocale;
            return FallbackLocale;
        }

        public static CultureInfo NumberCulture(string resolvedLocale)
        {
            var cultureName = string.Equals(resolvedLocale, LongQaLocale, StringComparison.Ordinal)
                ? "de-DE"
                : string.Equals(resolvedLocale, RussianLocale, StringComparison.Ordinal)
                    ? "ru-RU"
                    : "en-US";
            try
            {
                return CultureInfo.GetCultureInfo(cultureName);
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.InvariantCulture;
            }
        }

        public static string Get(string resolvedLocale, UiTextKey key)
        {
            var index = (int)key;
            if (index < 0 || index >= English.Length)
                throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown UI text key.");
            var table = string.Equals(resolvedLocale, LongQaLocale, StringComparison.Ordinal)
                ? LongQa
                : string.Equals(resolvedLocale, RussianLocale, StringComparison.Ordinal)
                    ? Russian
                    : English;
            var value = table[index];
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"UI locale '{resolvedLocale}' has no value for {key}.");
            return value;
        }

        public static void ValidateOrThrow()
        {
            var keyCount = Enum.GetValues(typeof(UiTextKey)).Length;
            if (English.Length != keyCount || Russian.Length != keyCount || LongQa.Length != keyCount)
                throw new InvalidOperationException(
                    $"UI locale table size drifted: keys={keyCount}, en={English.Length}, " +
                    $"ru={Russian.Length}, qa={LongQa.Length}.");
            foreach (UiTextKey key in Enum.GetValues(typeof(UiTextKey)))
            {
                _ = Get(FallbackLocale, key);
                _ = Get(RussianLocale, key);
                _ = Get(LongQaLocale, key);
                if (key != UiTextKey.GameTitle &&
                    string.Equals(Get(FallbackLocale, key), Get(RussianLocale, key),
                        StringComparison.Ordinal))
                    throw new InvalidOperationException($"Russian UI text {key} still matches English.");
            }
            if (!string.Equals(ResolveLocale("ru-RU"), RussianLocale, StringComparison.Ordinal))
                throw new InvalidOperationException("Russian regional locales must resolve to the Russian catalog.");
            if (!string.Equals(ResolveLocale("unsupported-locale"), FallbackLocale, StringComparison.Ordinal))
                throw new InvalidOperationException("Unknown UI locales must resolve to the English fallback.");
        }
    }

    [Serializable]
    public struct UiTextBinding
    {
        [SerializeField] private UiTextKey key;
        [SerializeField] private Text target;

        public UiTextBinding(UiTextKey textKey, Text textTarget)
        {
            key = textKey;
            target = textTarget;
        }

        public UiTextKey Key => key;
        public Text Target => target;
    }

}
