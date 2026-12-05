using System;
using System.Collections.Generic;
using System.Linq;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// Declarative catalogue of the ADS-R01..R11 regression scenarios. Pure data —
    /// EditMode tests validate the catalogue itself; PlayMode tests resolve a
    /// scenario by id and execute it against a production scene.
    /// </summary>
    public sealed class AbsorptionScenarioContract
    {
        public string Id;
        public string Title;
        /// <summary>Production scene the scenario executes against.</summary>
        public string ScenePath;
        /// <summary>Whether the scenario needs a real render path (cannot run under -nographics).</summary>
        public bool RequiresGraphics;
        /// <summary>Fixed-time budget in seconds; every bounded wait must stay below this.</summary>
        public float BudgetSeconds;
        /// <summary>
        /// Stable ids (or "name:&lt;substring&gt;" family selectors) of the production
        /// fixtures this scenario exercises.
        /// </summary>
        public string[] FixtureIds;
        /// <summary>True when the scenario is a blocked/Player-only proof (ADS-R11).</summary>
        public bool PlayerProofOnly;
    }

    public static class AbsorptionScenarioCatalogue
    {
        public const string CityScene =
            "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";
        public const string RcScene =
            "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";

        public const string Person = "dx-person-92";
        public const string Bush = "dapa-city-043-f75f2326";
        public const string Car = "dapa-cars-002-f4e73d78";
        public const string Crate = "dx-market-crate-123";
        public const string Bench = "dapa-city-057-6458a4c9";
        public const string Conifer = "dapa-palmov-165-43c91a3a";
        public const string Van = "dapa-cars-006-789bb11b";
        public const string Timber = "dx-split-45";

        public static readonly AbsorptionScenarioContract[] All =
        {
            new AbsorptionScenarioContract
            {
                Id = "ADS-R01",
                Title = "Visible-fit bodies are consumed without Turbo even when the broad proxy does not fit",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 60f,
                FixtureIds = new[] { Person, Bush, Car, Crate }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R02",
                Title = "Source geometry controls the fit boundary at yaw 0/37/90 with ±.001m margin",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 40f,
                FixtureIds = new[] { Crate }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R03",
                Title = "Narrow trunk enters before the crown; an incompatible crown stays supported, unscored",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 30f,
                FixtureIds = new[] { Conifer }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R04",
                Title = "Bench tips when its centre of mass loses real support; bridge on both rims stays supported",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 40f,
                FixtureIds = new[] { Bench }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R05",
                Title = "Vehicle motor releases only after real support is lost; Turbo does not decide capture",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 30f,
                FixtureIds = new[] { Van }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R06",
                Title = "House and plane descend visibly into the deep pit before exactly one score and pooling",
                ScenePath = CityScene,
                RequiresGraphics = true,
                BudgetSeconds = 60f,
                FixtureIds = new[] { "name:house", "name:plane" }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R07",
                Title = "Aperture leaving during partial entry restores solid support; no score, no ghosting",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 30f,
                FixtureIds = new[] { Car }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R08",
                Title = "Aperture leaving after full clearance keeps the body falling; reset restores state",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 40f,
                FixtureIds = new[] { Crate }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R09",
                Title = "Pause and reset preserve one-score-per-generation and leave no stale state",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 30f,
                FixtureIds = new[] { Car }
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R10",
                Title = "Clean 40-second production route bounds cached mesh memory and object growth",
                ScenePath = CityScene,
                RequiresGraphics = false,
                BudgetSeconds = 60f,
                FixtureIds = Array.Empty<string>()
            },
            new AbsorptionScenarioContract
            {
                Id = "ADS-R11",
                Title = "macOS Player receipt binds the built runtime assembly to the candidate SHA",
                ScenePath = RcScene,
                RequiresGraphics = true,
                BudgetSeconds = 0f,
                FixtureIds = Array.Empty<string>(),
                PlayerProofOnly = true
            }
        };

        public static AbsorptionScenarioContract ById(string id)
        {
            return All.FirstOrDefault(s => s.Id == id);
        }

        public static IEnumerable<AbsorptionScenarioContract> RunnableInEditor()
        {
            return All.Where(s => !s.PlayerProofOnly);
        }
    }
}
