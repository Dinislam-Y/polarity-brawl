using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolarityBrawl.Runtime.Appearance
{
    /// <summary>
    /// First-release appearance roster. The player's visible identity is the aperture rim tint;
    /// every entry maps to a procedural preview swatch and a per-renderer tint, never to a
    /// copied reference skin. Free entries are always usable; reward-locked entries open only
    /// through an owned "appearance" grant receipt in the unified profile.
    /// </summary>
    public static class PlayerAppearanceCatalog
    {
        public const string DefaultId = "obsidian";
        public const string GrantPlacement = "appearance";

        /// <summary>Authored baseline — matches PB_MAT_ApertureWarmWhite _BaseColor.</summary>
        public static readonly Color32 AuthoredRimColor = new Color32(49, 54, 61, 255);

        private static readonly CategoryDefinition[] CategoryDefinitions =
        {
            new CategoryDefinition("classic", "Классика", "Classic"),
            new CategoryDefinition("signal", "Сигнальные", "Signal")
        };

        private static readonly AppearanceDefinition[] Definitions =
        {
            new AppearanceDefinition(DefaultId, "classic",
                "Обсидиан", "Obsidian", AuthoredRimColor, false),
            new AppearanceDefinition("mint", "classic",
                "Мята", "Mint", new Color32(121, 224, 190, 255), false),
            new AppearanceDefinition("coral", "classic",
                "Коралл", "Coral", new Color32(240, 126, 103, 255), false),
            new AppearanceDefinition("amber", "classic",
                "Янтарь", "Amber", new Color32(241, 174, 85, 255), false),
            new AppearanceDefinition("lagoon", "classic",
                "Лагуна", "Lagoon", new Color32(78, 183, 203, 255), false),
            new AppearanceDefinition("aurora", "signal",
                "Аврора", "Aurora", new Color32(176, 122, 240, 255), true),
            new AppearanceDefinition("solar", "signal",
                "Солнечный", "Solar", new Color32(250, 214, 92, 255), true)
        };

        public static IReadOnlyList<CategoryDefinition> Categories { get; } =
            Array.AsReadOnly(CategoryDefinitions);
        public static IReadOnlyList<AppearanceDefinition> Appearances { get; } =
            Array.AsReadOnly(Definitions);

        public static AppearanceDefinition FindById(string id)
        {
            foreach (var definition in Definitions)
                if (string.Equals(definition.Id, id, StringComparison.Ordinal)) return definition;
            return null;
        }

        /// <summary>Fail closed: an unknown, empty, or missing stored id resolves to the free default.</summary>
        public static AppearanceDefinition Resolve(string id) => FindById(id) ?? FindById(DefaultId);

        /// <summary>Free items are always unlocked; locked items need a matching owned grant.</summary>
        public static bool IsUnlocked(AppearanceDefinition definition, PlayerProfile profile)
        {
            if (definition == null) return false;
            if (!definition.RewardLocked) return true;
            foreach (var grant in profile?.grants ?? Array.Empty<PublicationGrant>())
                if (grant != null && grant.placement == GrantPlacement &&
                    grant.itemId == definition.Id)
                    return true;
            return false;
        }

        public static CategoryDefinition FindCategory(string id)
        {
            foreach (var category in CategoryDefinitions)
                if (string.Equals(category.Id, id, StringComparison.Ordinal)) return category;
            return null;
        }

        public sealed class CategoryDefinition
        {
            internal CategoryDefinition(string id, string russianName, string englishName)
            {
                Id = id;
                RussianName = russianName;
                EnglishName = englishName;
            }

            public string Id { get; }
            public string RussianName { get; }
            public string EnglishName { get; }
            public string Name(bool russian) => russian ? RussianName : EnglishName;
        }

        public sealed class AppearanceDefinition
        {
            internal AppearanceDefinition(string id, string categoryId, string russianName,
                string englishName, Color32 rimColor, bool rewardLocked)
            {
                Id = id;
                CategoryId = categoryId;
                RussianName = russianName;
                EnglishName = englishName;
                RimColor = rimColor;
                RewardLocked = rewardLocked;
            }

            public string Id { get; }
            public string CategoryId { get; }
            public string RussianName { get; }
            public string EnglishName { get; }
            public Color32 RimColor { get; }
            public bool RewardLocked { get; }
            public string Name(bool russian) => russian ? RussianName : EnglishName;
        }
    }
}
