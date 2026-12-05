using System;
using System.Collections.Generic;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;

namespace PolarityBrawl.Runtime.SourceCampaign
{
    public static class SourceCampaignCatalog
    {
        public const string Revision = "U13-4mU58Cw3xQY_U12-QMe6_djh2jI_2026-07";
        public const string Folder = "Assets/PolarityBrawl/Scenes/SourceCampaign/";
        public static readonly string[] LevelIds = { "L001", "L002", "L003", "L004", "L005" };
        public static readonly IReadOnlyList<CityMapSceneCatalog.MapDefinition> Cards = CreateCards();
        public static string ScenePath(string id) => IsLevel(id) ? Folder + "Source" + id + ".unity" : null;
        public static bool IsLevel(string id) => Array.IndexOf(LevelIds, id) >= 0;
        public static int Ordinal(string id) => Array.IndexOf(LevelIds, id) + 1;
        public static string Next(string id) => Ordinal(id) > 0 && Ordinal(id) < LevelIds.Length ? LevelIds[Ordinal(id)] : null;
        public static bool IsScene(string path) => FindScene(path) != null;
        public static string FindScene(string path)
        {
            foreach (var id in LevelIds) if (ScenePath(id) == path) return id;
            return null;
        }
        public static int GoalPoints(string id) => id == "L001" ? 500 : id == "L002" ? 1000 : id == "L003" ? 1500 : 0;
        public static float Duration(string id) => id == "L001" ? 900f : 600f;
        public static bool Unlocked(string id) => IsLevel(id) && Ordinal(id) <= PlayerProfileService.Profile.campaign.highestUnlockedLevel;
        private static IReadOnlyList<CityMapSceneCatalog.MapDefinition> CreateCards()
        {
            var cards = new List<CityMapSceneCatalog.MapDefinition>();
            foreach (var id in LevelIds)
                cards.Add(new CityMapSceneCatalog.MapDefinition(id, ScenePath(id), "",
                    "Уровень " + Ordinal(id), "LEVEL " + Ordinal(id),
                    id == "L001" ? "500 очков, затем поглоти башню" : GoalPoints(id) > 0 ? GoalPoints(id) + " очков" : "Поглоти все цели",
                    id == "L001" ? "500 points, then eat the tower" : GoalPoints(id) > 0 ? GoalPoints(id) + " points" : "Eat everything",
                    new Color32(39, 171, 237, 255), true));
            return cards.AsReadOnly();
        }
    }
}
