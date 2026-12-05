using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    /// <summary>
    /// Frozen editor-side authority for the living-traffic overlay. The source-prefab GUIDs are compiled
    /// here deliberately: neither the baker nor runtime may infer a living role from an asset name or tier.
    /// </summary>
    internal static class LivingTrafficBakeContract
    {
        internal const string AllowlistRepositoryPath =
            "docs/tasks/living-traffic-fugitives/ASSET_ALLOWLIST.csv";
        internal const string AllowlistSha256 =
            "ad1b3fb00880967ef09fa348f288aa1921612556a5e09552eec316035a762db2";
        internal const string RosterExtensionRepositoryPath =
            "docs/tasks/natural-fugitive-motion/VEHICLE_ROSTER_EXTENSION.csv";
        internal const string RosterExtensionSha256 =
            "755e163a230f041a401b039a97e68e0f2ef9c3c5162c63c6797913f94c1cd2e1";
        internal const string ReceiptPath =
            "Assets/PolarityBrawl/Settings/DownloadedAssetsProductionArena/LTF_LivingTrafficReceipt.json";
        internal const string ReceiptSchema = "pb-living-traffic-production-arena-v2";
        internal const int AgentCount = 66;
        internal const int VehicleCount = 57;
        internal const int PersonCount = 9;
        internal const int NativeWheelRigCount = 31;
        internal const int ProxyWheelRigCount = 26;
        internal const int HumanoidRigCount = 9;
        internal const int NonRosterImportedWrapperCount = 355;

        internal const float PlayerBaseSpeed = 6.5f;
        internal const float PlayerTurboMultiplier = 1.65f;
        internal const float PlayerTurboSpeed = 10.725f;
        internal const float DecisionFrequencyHz = 10f;
        internal const float PredictedThreatSeconds = 0.35f;
        internal const float BoundarySteeringDistance = 3f;
        internal const float BoundaryInsetPadding = 0.15f;
        internal const float VehiclePersonCollisionChance = 0f;
        internal const float VehiclePersonAvoidanceDisableSeconds = 0f;
        internal const float VehicleCollisionPairCooldownSeconds = 0.25f;
        internal const float VehicleNudgeCoefficient = 0.12f;
        internal const float VehicleMaximumImpulse = 1.25f;
        internal const float VehicleMaximumFrontSteerDegrees = 30f;
        internal const float VehicleStuckProgressSpeed = 0.15f;
        internal const float VehicleStuckTriggerSeconds = 1.25f;
        internal const float VehicleRecoveryReverseSpeed = 1.2f;
        internal const float VehicleRecoveryMaximumSeconds = 0.8f;
        internal const float VehicleRecoveryCooldownSeconds = 2f;
        internal const float PersonGaitCycleMetres = 1.6f;
        internal const float PersonGaitBlendSeconds = 0.2f;
        internal const float PersonGaitBobMetres = 0.035f;
        internal const float PersonGaitLeanDegrees = 8f;
        internal const float PersonThighSwingDegrees = 32f;
        internal const float PersonKneeFlexDegrees = 48f;

        internal static readonly LivingTrafficProfile VehicleProfile = new LivingTrafficProfile(
            "vehicle", 3.6f, 5.2f, 18f, 1f, 12f, 120f, 3.5f, 16);
        internal static readonly LivingTrafficProfile PersonProfile = new LivingTrafficProfile(
            "person", 1.8f, 2.6f, 8f, 0.7f, 16f, 300f, 2f, 8);

        private static readonly LivingTrafficRosterEntry[] ParentRoster =
        {
            new LivingTrafficRosterEntry(128, "person", "PKG-FLORESWA", "5b47e8ac1ce6c5c479313da4094e8caf", "dapa-floreswa-003-5b47e8ac", "Assets/Floreswa/Prefabs/male01_1.prefab"),
            new LivingTrafficRosterEntry(129, "person", "PKG-FLORESWA", "cf551a8bd10eb4a4abc34c01305ff4da", "dapa-floreswa-004-cf551a8b", "Assets/Floreswa/Prefabs/male01_2.prefab"),
            new LivingTrafficRosterEntry(130, "person", "PKG-FLORESWA", "053ab6d91d6e8e3489aca136c8677459", "dapa-floreswa-005-053ab6d9", "Assets/Floreswa/Prefabs/male01_3.prefab"),
            new LivingTrafficRosterEntry(131, "person", "PKG-FLORESWA", "a168964764ff0eb40934c99bb292c446", "dapa-floreswa-006-a1689647", "Assets/Floreswa/Prefabs/male02_1.prefab"),
            new LivingTrafficRosterEntry(132, "person", "PKG-FLORESWA", "0577fdeb811a83a49887000239fb6ff5", "dapa-floreswa-007-0577fdeb", "Assets/Floreswa/Prefabs/male02_2.prefab"),
            new LivingTrafficRosterEntry(133, "person", "PKG-FLORESWA", "5a2d8713fea8b894e9553e5bbe284266", "dapa-floreswa-008-5a2d8713", "Assets/Floreswa/Prefabs/male02_3.prefab"),
            new LivingTrafficRosterEntry(134, "person", "PKG-FLORESWA", "5938e8ddb3b604a41bcd7c57821e1cb3", "dapa-floreswa-009-5938e8dd", "Assets/Floreswa/Prefabs/male03_1.prefab"),
            new LivingTrafficRosterEntry(135, "person", "PKG-FLORESWA", "04dadcfb8f3a78347aff46020e1aae74", "dapa-floreswa-010-04dadcfb", "Assets/Floreswa/Prefabs/male03_2.prefab"),
            new LivingTrafficRosterEntry(136, "person", "PKG-FLORESWA", "37bbbb489c971f94882d3ae7bcbd90e4", "dapa-floreswa-011-37bbbb48", "Assets/Floreswa/Prefabs/male03_3.prefab"),
            new LivingTrafficRosterEntry(150, "vehicle", "PKG-AWBM", "f4e73d783d681e04ca355f6c8a50af8e", "dapa-cars-002-f4e73d78", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Classic Car_9.prefab"),
            new LivingTrafficRosterEntry(151, "vehicle", "PKG-AWBM", "9c92406c14c380849bca38280c133c64", "dapa-cars-003-9c92406c", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Hatchback Car_15.prefab"),
            new LivingTrafficRosterEntry(152, "vehicle", "PKG-AWBM", "24895160902fca14ebd21bad6edc37cf", "dapa-cars-004-24895160", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Military Vehicle_3.prefab"),
            new LivingTrafficRosterEntry(153, "vehicle", "PKG-AWBM", "8c0f502c596c3c746a68e5631858c360", "dapa-cars-005-8c0f502c", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Monster Truck_12.prefab"),
            new LivingTrafficRosterEntry(154, "vehicle", "PKG-AWBM", "789bb11bfacf90443892854edcbb02f4", "dapa-cars-006-789bb11b", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/N Van_10.prefab"),
            new LivingTrafficRosterEntry(155, "vehicle", "PKG-AWBM", "d84787863a48b884e8c303159510c801", "dapa-cars-007-d8478786", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/N_Muscle Car_10.prefab"),
            new LivingTrafficRosterEntry(156, "vehicle", "PKG-AWBM", "eb1d6cef4963f9948a2d46b477134dfb", "dapa-cars-008-eb1d6cef", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Pick Up_11.prefab"),
            new LivingTrafficRosterEntry(157, "vehicle", "PKG-AWBM", "69cdbe0692ba4624b9259fb58689f06d", "dapa-cars-009-69cdbe06", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Police Car N_4.prefab"),
            new LivingTrafficRosterEntry(158, "vehicle", "PKG-AWBM", "041e4e3100f07184cacfe35dce34f022", "dapa-cars-010-041e4e31", "Assets/Awbmecreations/Mobile Optimize-Free Low Poly Cars/Prefabs/Sport Car_39.prefab"),
            new LivingTrafficRosterEntry(159, "vehicle", "PKG-PALMOV", "9326ab5cc5d909a4db0f4f584db07282", "dapa-palmov-196-9326ab5c", "Assets/Palmov Island/Low Poly Atmospheric Locations Pack/Prefabs/Vehicles/car SUV large yellow.prefab"),
            new LivingTrafficRosterEntry(160, "vehicle", "PKG-PALMOV", "1f930a93ff39c924a8b3c2ee421bd954", "dapa-palmov-197-1f930a93", "Assets/Palmov Island/Low Poly Atmospheric Locations Pack/Prefabs/Vehicles/car SUVs pickups lights red.prefab"),
            new LivingTrafficRosterEntry(161, "vehicle", "PKG-PALMOV", "166c323865f832a4cbca2fce8eaa3eeb", "dapa-palmov-203-166c3238", "Assets/Palmov Island/Low Poly Atmospheric Locations Pack/Prefabs/Vehicles/sedan car brown.prefab"),
            new LivingTrafficRosterEntry(184, "vehicle", "PKG-SKYDEN", "163210dddc5038c469594285e970e3f0", "dapa-skyden-004-163210dd", "Assets/Skyden_Games/Low Poly Environment/Prefabs/Car 1 .prefab"),
            new LivingTrafficRosterEntry(185, "vehicle", "PKG-SKYDEN", "097f938ab30dad44eb0996f9121199a9", "dapa-skyden-005-097f938a", "Assets/Skyden_Games/Low Poly Environment/Prefabs/Car 2 .prefab"),
            new LivingTrafficRosterEntry(186, "vehicle", "PKG-SKYDEN", "7de8886ae0ce24341aa407c8e3ec460a", "dapa-skyden-006-7de8886a", "Assets/Skyden_Games/Low Poly Environment/Prefabs/Car 3 .prefab"),
            new LivingTrafficRosterEntry(380, "vehicle", "PKG-VEN", "b3f4ad6e44f81784ba0ebe95aadf2a7d", "dapa-city-097-b3f4ad6e", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Ambulance_separate.prefab"),
            new LivingTrafficRosterEntry(381, "vehicle", "PKG-VEN", "de535534204e83f4e84497ac553192eb", "dapa-city-098-de535534", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Bus_color01_separate.prefab"),
            new LivingTrafficRosterEntry(382, "vehicle", "PKG-VEN", "3cfde9a41ff096140a1bfec6f262d0f0", "dapa-city-099-3cfde9a4", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Bus_color02_separate.prefab"),
            new LivingTrafficRosterEntry(383, "vehicle", "PKG-VEN", "e1697ef5073defa458e40968ffff2b30", "dapa-city-100-e1697ef5", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Bus_color03_separate.prefab"),
            new LivingTrafficRosterEntry(384, "vehicle", "PKG-VEN", "d267fbb9e36c6e4458c9a8756d725a79", "dapa-city-101-d267fbb9", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Car_color01_separate.prefab"),
            new LivingTrafficRosterEntry(385, "vehicle", "PKG-VEN", "12dd350c4c7e7754b807b38a22b4d078", "dapa-city-102-12dd350c", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Car_color02_separate.prefab"),
            new LivingTrafficRosterEntry(386, "vehicle", "PKG-VEN", "11a57a102cdb5e642899ceab079f1938", "dapa-city-103-11a57a10", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Car_color03_separate.prefab"),
            new LivingTrafficRosterEntry(390, "vehicle", "PKG-VEN", "fc2b2b65264c13f48a615fa7dbc2ef24", "dapa-city-107-fc2b2b65", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Pick up Truck_color01_separate.prefab"),
            new LivingTrafficRosterEntry(391, "vehicle", "PKG-VEN", "b1969db97c2d8604ba4bfe3000a13858", "dapa-city-108-b1969db9", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Pick up Truck_color02_separate.prefab"),
            new LivingTrafficRosterEntry(392, "vehicle", "PKG-VEN", "675baac8bae68964e948aabc6ff2857c", "dapa-city-109-675baac8", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Pick up Truck_color03_separate.prefab"),
            new LivingTrafficRosterEntry(393, "vehicle", "PKG-VEN", "a7b60e70606f80245b2f8bc7ce2fadb6", "dapa-city-110-a7b60e70", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Police Car_separate.prefab"),
            new LivingTrafficRosterEntry(394, "vehicle", "PKG-VEN", "1dabf884aa0716149a1bc775f0b620d8", "dapa-city-111-1dabf884", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_SUV_color01_separate.prefab"),
            new LivingTrafficRosterEntry(395, "vehicle", "PKG-VEN", "a7cd9ad30e9d4c146986aa1e6694b9e5", "dapa-city-112-a7cd9ad3", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_SUV_color02_separate.prefab"),
            new LivingTrafficRosterEntry(396, "vehicle", "PKG-VEN", "f0ffa104f4ba20b40a0421d7c2b5f098", "dapa-city-113-f0ffa104", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_SUV_color03_separate.prefab"),
            new LivingTrafficRosterEntry(397, "vehicle", "PKG-VEN", "fba5e236738a7c940b3a8d031c307794", "dapa-city-114-fba5e236", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Taxi_separate.prefab"),
            new LivingTrafficRosterEntry(398, "vehicle", "PKG-VEN", "636cb627739652c418fcc4f683a138b1", "dapa-city-115-636cb627", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Truck_color01_separate.prefab"),
            new LivingTrafficRosterEntry(399, "vehicle", "PKG-VEN", "f119644f5530c1044aa946bb6b18bb13", "dapa-city-116-f119644f", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Truck_color02_separate.prefab"),
            new LivingTrafficRosterEntry(400, "vehicle", "PKG-VEN", "1508f459923b7df4889f466e17864ab4", "dapa-city-117-1508f459", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Truck_color03_separate.prefab")
        };

        private static readonly LivingTrafficRosterEntry[] ExtensionRoster =
        {
            new LivingTrafficRosterEntry(70, "vehicle", "PKG-VEN", "979de0ac65f6d2b48a89e9088986637f", "dapa-city-125-979de0ac", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Container_color01.prefab"),
            new LivingTrafficRosterEntry(71, "vehicle", "PKG-VEN", "d20839e362efa3d4baa3d2ce1b4f2df4", "dapa-city-127-d20839e3", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Container_color03.prefab"),
            new LivingTrafficRosterEntry(72, "vehicle", "PKG-VEN", "81c050d9e127fdd45af1f6b8da476b2b", "dapa-city-129-81c050d9", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Pick up Truck_color02.prefab"),
            new LivingTrafficRosterEntry(73, "vehicle", "PKG-VEN", "1af0a2c8773f85c40bdb120f32cd8a8a", "dapa-city-131-1af0a2c8", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Police Car.prefab"),
            new LivingTrafficRosterEntry(74, "vehicle", "PKG-VEN", "cffe1734bc43bcb47b6433ebca05c04c", "dapa-city-136-cffe1734", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Truck_color01.prefab"),
            new LivingTrafficRosterEntry(75, "vehicle", "PKG-VEN", "993432d7809c9bf489a5a96006618fef", "dapa-city-138-993432d7", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Truck_color03.prefab"),
            new LivingTrafficRosterEntry(162, "vehicle", "PKG-VEN", "9b25e71fd5b7ac6469539d930c6dc2e6", "dapa-city-118-9b25e71f", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Ambulance.prefab"),
            new LivingTrafficRosterEntry(163, "vehicle", "PKG-VEN", "9500f0cdde0097a4aac35ced7c1935d7", "dapa-city-119-9500f0cd", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Bus_color01.prefab"),
            new LivingTrafficRosterEntry(164, "vehicle", "PKG-VEN", "a119eb0fa059db34bbaef286c1af1696", "dapa-city-122-a119eb0f", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Car_color01.prefab"),
            new LivingTrafficRosterEntry(165, "vehicle", "PKG-VEN", "81835658bbd378143a0f525b8552f557", "dapa-city-123-81835658", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Car_color02.prefab"),
            new LivingTrafficRosterEntry(166, "vehicle", "PKG-VEN", "c98da428142c39c42bb62c454958cd1f", "dapa-city-124-c98da428", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Car_color03.prefab"),
            new LivingTrafficRosterEntry(167, "vehicle", "PKG-VEN", "288b117258616aa4f928ba6f91dc47c3", "dapa-city-132-288b1172", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_SUV_color01.prefab"),
            new LivingTrafficRosterEntry(168, "vehicle", "PKG-VEN", "b0ad868427d8c8a4b86144f9786776d3", "dapa-city-133-b0ad8684", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_SUV_color02.prefab"),
            new LivingTrafficRosterEntry(169, "vehicle", "PKG-VEN", "00d77ce56096de34eb6645947a0f8925", "dapa-city-134-00d77ce5", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_SUV_color03.prefab"),
            new LivingTrafficRosterEntry(358, "vehicle", "PKG-VEN", "79ef5961b86276943ab5da38ae9f2e4b", "dapa-city-120-79ef5961", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Bus_color02.prefab"),
            new LivingTrafficRosterEntry(364, "vehicle", "PKG-VEN", "f269a0a343ed94c4e908a388c940ea06", "dapa-city-121-f269a0a3", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Bus_color03.prefab"),
            new LivingTrafficRosterEntry(365, "vehicle", "PKG-VEN", "6fa2aa0a1d56aba4a8884471618de9e4", "dapa-city-126-6fa2aa0a", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Container_color02.prefab"),
            new LivingTrafficRosterEntry(366, "vehicle", "PKG-VEN", "93d0d450ec8b42e46b724bf2bbee330b", "dapa-city-128-93d0d450", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Pick up Truck_color01.prefab"),
            new LivingTrafficRosterEntry(367, "vehicle", "PKG-VEN", "ce2dd4bb67fdc684dac928dc2cfb7a0f", "dapa-city-130-ce2dd4bb", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Pick up Truck_color03.prefab"),
            new LivingTrafficRosterEntry(368, "vehicle", "PKG-VEN", "05aec82adc02f16409639716322b1673", "dapa-city-135-05aec82a", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Taxi.prefab"),
            new LivingTrafficRosterEntry(369, "vehicle", "PKG-VEN", "e218686c5655fad46a02ebfb004972ee", "dapa-city-137-e218686c", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Static Wheels/Vehicle_Truck_color02.prefab"),
            new LivingTrafficRosterEntry(387, "vehicle", "PKG-VEN", "b836817eff26a034bbd13884590ce648", "dapa-city-104-b836817e", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Container_color01_separate.prefab"),
            new LivingTrafficRosterEntry(388, "vehicle", "PKG-VEN", "025a3497fa872fe4ebfed7edb8eb310c", "dapa-city-105-025a3497", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Container_color02_separate.prefab"),
            new LivingTrafficRosterEntry(389, "vehicle", "PKG-VEN", "a8a6e2e210e71bc4ab5ba85122928ac8", "dapa-city-106-a8a6e2e2", "Assets/SimplePoly City - Low Poly Assets/Prefab/Vehicles/Vehicle with Separated Wheels/Vehicle_Container_color03_separate.prefab")
        };

        internal static readonly LivingTrafficRosterEntry[] Roster = ParentRoster
            .Concat(ExtensionRoster)
            .OrderBy(item => item.ordinal)
            .ToArray();

        private static readonly HashSet<string> ProxyWheelSourceGuids = new HashSet<string>(
            new[]
            {
                "24895160902fca14ebd21bad6edc37cf",
                "69cdbe0692ba4624b9259fb58689f06d",
                "163210dddc5038c469594285e970e3f0",
                "097f938ab30dad44eb0996f9121199a9",
                "7de8886ae0ce24341aa407c8e3ec460a",
                "979de0ac65f6d2b48a89e9088986637f",
                "d20839e362efa3d4baa3d2ce1b4f2df4",
                "81c050d9e127fdd45af1f6b8da476b2b",
                "1af0a2c8773f85c40bdb120f32cd8a8a",
                "cffe1734bc43bcb47b6433ebca05c04c",
                "993432d7809c9bf489a5a96006618fef",
                "9b25e71fd5b7ac6469539d930c6dc2e6",
                "9500f0cdde0097a4aac35ced7c1935d7",
                "a119eb0fa059db34bbaef286c1af1696",
                "81835658bbd378143a0f525b8552f557",
                "c98da428142c39c42bb62c454958cd1f",
                "288b117258616aa4f928ba6f91dc47c3",
                "b0ad868427d8c8a4b86144f9786776d3",
                "00d77ce56096de34eb6645947a0f8925",
                "79ef5961b86276943ab5da38ae9f2e4b",
                "f269a0a343ed94c4e908a388c940ea06",
                "6fa2aa0a1d56aba4a8884471618de9e4",
                "93d0d450ec8b42e46b724bf2bbee330b",
                "ce2dd4bb67fdc684dac928dc2cfb7a0f",
                "05aec82adc02f16409639716322b1673",
                "e218686c5655fad46a02ebfb004972ee"
            },
            StringComparer.Ordinal);

        internal static string ExpectedVisualRig(LivingTrafficRosterEntry entry)
        {
            if (entry.role == PersonProfile.role) return "humanoid";
            return ProxyWheelSourceGuids.Contains(entry.sourceGuid) ? "proxy_wheels" : "native_wheels";
        }

        internal static LivingTrafficProfile ProfileFor(string role)
        {
            if (string.Equals(role, VehicleProfile.role, StringComparison.Ordinal)) return VehicleProfile;
            if (string.Equals(role, PersonProfile.role, StringComparison.Ordinal)) return PersonProfile;
            throw new InvalidOperationException("Unknown living-traffic role: " + role);
        }

        internal static bool TryGetBySourceGuid(
            string sourceGuid,
            out LivingTrafficRosterEntry entry,
            out int coordinatorOrder)
        {
            for (var index = 0; index < Roster.Length; index++)
            {
                if (!string.Equals(Roster[index].sourceGuid, sourceGuid, StringComparison.Ordinal)) continue;
                entry = Roster[index];
                coordinatorOrder = index;
                return true;
            }
            entry = default;
            coordinatorOrder = -1;
            return false;
        }

        internal static void ValidateCompiledRosterAndFrozenCsv()
        {
            Require(Roster.Length == AgentCount &&
                    Roster.Count(item => item.role == VehicleProfile.role) == VehicleCount &&
                    Roster.Count(item => item.role == PersonProfile.role) == PersonCount,
                "Compiled living-traffic role counts are not 66/57/9.");
            Require(Roster.Count(item => ExpectedVisualRig(item) == "native_wheels") == NativeWheelRigCount &&
                    Roster.Count(item => ExpectedVisualRig(item) == "proxy_wheels") == ProxyWheelRigCount &&
                    Roster.Count(item => ExpectedVisualRig(item) == "humanoid") == HumanoidRigCount,
                "Compiled living-traffic visual-rig counts are not 31/26/9.");
            Require(ProxyWheelSourceGuids.Count == ProxyWheelRigCount &&
                    ProxyWheelSourceGuids.All(guid =>
                        Roster.Any(item => item.role == VehicleProfile.role && item.sourceGuid == guid)),
                "Compiled proxy-wheel GUID authority contains a missing or non-vehicle source.");
            Require(Roster.Select(item => item.ordinal).SequenceEqual(Roster.Select(item => item.ordinal).OrderBy(value => value)),
                "Compiled living-traffic roster is not in ascending DAPA ordinal order.");
            Require(Roster.Select(item => item.ordinal).Distinct().Count() == AgentCount &&
                    Roster.Select(item => item.sourceGuid).Distinct(StringComparer.Ordinal).Count() == AgentCount &&
                    Roster.Select(item => item.stableInstanceId).Distinct(StringComparer.Ordinal).Count() == AgentCount &&
                    Roster.All(item => item.sourceGuid.Length == 32 &&
                                       item.sourceGuid.All(IsLowerHexadecimal)),
                "Compiled living-traffic roster has duplicate or malformed identity fields.");
            ValidateProfile(VehicleProfile);
            ValidateProfile(PersonProfile);

            var csvPath = RepositoryPath(AllowlistRepositoryPath);
            Require(File.Exists(csvPath), "Frozen parent living-traffic allowlist is missing.");
            Require(Sha256(csvPath) == AllowlistSha256,
                "Frozen parent living-traffic allowlist SHA-256 mismatch.");
            var lines = File.ReadAllLines(csvPath, Encoding.UTF8);
            Require(lines.Length == ParentRoster.Length + 1 &&
                    lines[0] == "ordinal,role,package_id,source_prefab_guid,stable_instance_id,source_file",
                "Frozen parent living-traffic allowlist header or row count drifted.");
            for (var index = 0; index < ParentRoster.Length; index++)
            {
                var cells = ParseCsvLine(lines[index + 1]);
                var expected = ParentRoster[index];
                Require(cells.Count == 6 &&
                        int.Parse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture) == expected.ordinal &&
                        cells[1] == expected.role && cells[2] == expected.packageId &&
                        cells[3] == expected.sourceGuid && cells[4] == expected.stableInstanceId &&
                        cells[5] == expected.sourcePath,
                    "Compiled parent living-traffic roster differs from frozen CSV row " + (index + 2) + ".");
            }

            var extensionPath = RepositoryPath(RosterExtensionRepositoryPath);
            Require(File.Exists(extensionPath), "Frozen living-traffic roster extension is missing.");
            Require(Sha256(extensionPath) == RosterExtensionSha256,
                "Frozen living-traffic roster extension SHA-256 mismatch.");
            var extensionLines = File.ReadAllLines(extensionPath, Encoding.UTF8);
            Require(extensionLines.Length == ExtensionRoster.Length + 1 &&
                    extensionLines[0] ==
                    "ordinal,role,visual_rig,package_id,source_prefab_guid,stable_instance_id,source_file",
                "Frozen living-traffic roster extension header or row count drifted.");
            for (var index = 0; index < ExtensionRoster.Length; index++)
            {
                var cells = ParseCsvLine(extensionLines[index + 1]);
                var expected = ExtensionRoster[index];
                Require(cells.Count == 7 &&
                        int.Parse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture) == expected.ordinal &&
                        cells[1] == expected.role && cells[2] == ExpectedVisualRig(expected) &&
                        cells[3] == expected.packageId && cells[4] == expected.sourceGuid &&
                        cells[5] == expected.stableInstanceId && cells[6] == expected.sourcePath,
                    "Compiled living-traffic extension differs from frozen CSV row " + (index + 2) + ".");
            }
        }

        internal static LivingTrafficReceipt ReadReceipt()
        {
            var path = AbsoluteAssetPath(ReceiptPath);
            Require(File.Exists(path), "Living-traffic bake receipt is missing.");
            var receipt = JsonUtility.FromJson<LivingTrafficReceipt>(File.ReadAllText(path, Encoding.UTF8));
            Require(receipt != null && receipt.agents != null, "Living-traffic bake receipt is malformed.");
            return receipt;
        }

        internal static string ReadPreviousIntegrityOrEmpty()
        {
            var path = AbsoluteAssetPath(ReceiptPath);
            if (!File.Exists(path)) return string.Empty;
            try
            {
                var receipt = JsonUtility.FromJson<LivingTrafficReceipt>(File.ReadAllText(path, Encoding.UTF8));
                return receipt != null && receipt.schema == ReceiptSchema
                    ? receipt.integritySha256 ?? string.Empty
                    : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        internal static void WriteReceipt(LivingTrafficReceipt receipt)
        {
            receipt.integritySha256 = ReceiptIntegrityDigest(receipt);
            File.WriteAllText(AbsoluteAssetPath(ReceiptPath), JsonUtility.ToJson(receipt, true),
                new UTF8Encoding(false));
            AssetDatabase.ImportAsset(ReceiptPath, ImportAssetOptions.ForceSynchronousImport);
        }

        internal static string ReceiptIntegrityDigest(LivingTrafficReceipt receipt)
        {
            var builder = new StringBuilder();
            builder.Append(receipt.schema).Append('|').Append(receipt.scene).Append('|')
                .Append(receipt.allowlistSha256).Append('|').Append(receipt.rosterExtensionSha256).Append('|')
                .Append(receipt.dapaReceiptSha256).Append('|')
                .Append(receipt.dapaMappingSha256).Append('|').Append(receipt.agentCount).Append('|')
                .Append(receipt.vehicleCount).Append('|').Append(receipt.personCount).Append('|')
                .Append(receipt.nativeWheelRigCount).Append('|').Append(receipt.proxyWheelRigCount).Append('|')
                .Append(receipt.humanoidRigCount).Append('|')
                .Append(Format(receipt.playerBaseSpeed)).Append('|')
                .Append(Format(receipt.playerTurboMultiplier)).Append('|')
                .Append(Format(receipt.playerTurboSpeed)).Append('|')
                .Append(Format(receipt.decisionFrequencyHz)).Append('|')
                .Append(Format(receipt.predictedThreatSeconds)).Append('|')
                .Append(Format(receipt.boundarySteeringDistance)).Append('|')
                .Append(Format(receipt.boundaryInsetPadding)).Append('|')
                .Append(Format(receipt.vehiclePersonCollisionChance)).Append('|')
                .Append(Format(receipt.vehiclePersonAvoidanceDisableSeconds)).Append('|')
                .Append(Format(receipt.vehicleCollisionPairCooldownSeconds)).Append('|')
                .Append(Format(receipt.vehicleNudgeCoefficient)).Append('|')
                .Append(Format(receipt.vehicleMaximumImpulse)).Append('|')
                .Append(Format(receipt.vehicleMaximumFrontSteerDegrees)).Append('|')
                .Append(Format(receipt.vehicleStuckProgressSpeed)).Append('|')
                .Append(Format(receipt.vehicleStuckTriggerSeconds)).Append('|')
                .Append(Format(receipt.vehicleRecoveryReverseSpeed)).Append('|')
                .Append(Format(receipt.vehicleRecoveryMaximumSeconds)).Append('|')
                .Append(Format(receipt.vehicleRecoveryCooldownSeconds)).Append('|')
                .Append(Format(receipt.personGaitCycleMetres)).Append('|')
                .Append(Format(receipt.personGaitBlendSeconds)).Append('|')
                .Append(Format(receipt.personGaitBobMetres)).Append('|')
                .Append(Format(receipt.personGaitLeanDegrees)).Append('|')
                .Append(Format(receipt.personThighSwingDegrees)).Append('|')
                .Append(Format(receipt.personKneeFlexDegrees)).Append('\n');
            foreach (var item in receipt.agents.OrderBy(value => value.coordinatorOrder))
            {
                builder.Append(item.coordinatorOrder).Append('|').Append(item.dapaOrdinal).Append('|')
                    .Append(item.role).Append('|').Append(item.packageId).Append('|')
                    .Append(item.sourceGuid).Append('|').Append(item.sourcePath).Append('|')
                    .Append(item.stableInstanceId).Append('|').Append(item.wrapperPath).Append('|')
                    .Append(item.runtimeBodyPath).Append('|').Append(item.rigidbodyPath).Append('|')
                    .Append(item.visualPivotPath).Append('|').Append(item.motionRigPath).Append('|')
                    .Append(item.visualRig).Append('|').Append(item.motionVisualsPath).Append('|')
                    .Append(item.wheelBindingCount).Append('|').Append(item.frontWheelBindingCount).Append('|')
                    .Append(item.humanoidBoneBindingCount).Append('|')
                    .Append(Format(item.cruiseSpeed)).Append('|')
                    .Append(Format(item.fleeSpeed)).Append('|').Append(Format(item.threatEdgeDistance)).Append('|')
                    .Append(Format(item.threatMemorySeconds)).Append('|').Append(Format(item.acceleration)).Append('|')
                    .Append(Format(item.turnDegreesPerSecond)).Append('|').Append(Format(item.probeLookahead)).Append('|')
                    .Append(item.rewardHalfUnits).Append('|').Append(Format(item.expectedMass)).Append('\n');
            }
            return Sha256(Encoding.UTF8.GetBytes(builder.ToString()));
        }

        internal static string Sha256Asset(string assetPath) => Sha256(AbsoluteAssetPath(assetPath));

        private static void ValidateProfile(LivingTrafficProfile profile)
        {
            Require(IsFinitePositive(profile.cruiseSpeed) && IsFinitePositive(profile.fleeSpeed) &&
                    IsFinitePositive(profile.threatEdgeDistance) && IsFinitePositive(profile.threatMemorySeconds) &&
                    IsFinitePositive(profile.acceleration) && IsFinitePositive(profile.turnDegreesPerSecond) &&
                    IsFinitePositive(profile.probeLookahead) && profile.rewardHalfUnits > 0,
                "Living-traffic profile contains a non-finite or non-positive value: " + profile.role);
        }

        private static List<string> ParseCsvLine(string line)
        {
            var result = new List<string>();
            var cell = new StringBuilder();
            var quoted = false;
            for (var index = 0; index < line.Length; index++)
            {
                var character = line[index];
                if (quoted)
                {
                    if (character == '"' && index + 1 < line.Length && line[index + 1] == '"')
                    {
                        cell.Append('"');
                        index++;
                    }
                    else if (character == '"') quoted = false;
                    else cell.Append(character);
                }
                else if (character == '"') quoted = true;
                else if (character == ',')
                {
                    result.Add(cell.ToString());
                    cell.Clear();
                }
                else cell.Append(character);
            }
            Require(!quoted, "Frozen living-traffic CSV contains an unterminated quoted cell.");
            result.Add(cell.ToString());
            return result;
        }

        private static bool IsLowerHexadecimal(char value) =>
            value >= '0' && value <= '9' || value >= 'a' && value <= 'f';

        private static bool IsFinitePositive(float value) =>
            value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);

        private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static string RepositoryPath(string relativePath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", relativePath));

        private static string AbsoluteAssetPath(string assetPath) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        private static string Sha256(string path)
        {
            using var algorithm = SHA256.Create();
            using var stream = File.OpenRead(path);
            return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static string Sha256(byte[] bytes)
        {
            using var algorithm = SHA256.Create();
            return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", string.Empty)
                .ToLowerInvariant();
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal readonly struct LivingTrafficRosterEntry
        {
            internal readonly int ordinal;
            internal readonly string role;
            internal readonly string packageId;
            internal readonly string sourceGuid;
            internal readonly string stableInstanceId;
            internal readonly string sourcePath;

            internal LivingTrafficRosterEntry(int ordinal, string role, string packageId, string sourceGuid,
                string stableInstanceId, string sourcePath)
            {
                this.ordinal = ordinal;
                this.role = role;
                this.packageId = packageId;
                this.sourceGuid = sourceGuid;
                this.stableInstanceId = stableInstanceId;
                this.sourcePath = sourcePath;
            }
        }

        internal readonly struct LivingTrafficProfile
        {
            internal readonly string role;
            internal readonly float cruiseSpeed;
            internal readonly float fleeSpeed;
            internal readonly float threatEdgeDistance;
            internal readonly float threatMemorySeconds;
            internal readonly float acceleration;
            internal readonly float turnDegreesPerSecond;
            internal readonly float probeLookahead;
            internal readonly int rewardHalfUnits;

            internal LivingTrafficProfile(string role, float cruiseSpeed, float fleeSpeed,
                float threatEdgeDistance, float threatMemorySeconds, float acceleration,
                float turnDegreesPerSecond, float probeLookahead, int rewardHalfUnits)
            {
                this.role = role;
                this.cruiseSpeed = cruiseSpeed;
                this.fleeSpeed = fleeSpeed;
                this.threatEdgeDistance = threatEdgeDistance;
                this.threatMemorySeconds = threatMemorySeconds;
                this.acceleration = acceleration;
                this.turnDegreesPerSecond = turnDegreesPerSecond;
                this.probeLookahead = probeLookahead;
                this.rewardHalfUnits = rewardHalfUnits;
            }
        }

        [Serializable]
        internal sealed class LivingTrafficReceipt
        {
            public string schema;
            public string scene;
            public string allowlistSha256;
            public string rosterExtensionSha256;
            public string dapaReceiptSha256;
            public string dapaMappingSha256;
            public int agentCount;
            public int vehicleCount;
            public int personCount;
            public int nativeWheelRigCount;
            public int proxyWheelRigCount;
            public int humanoidRigCount;
            public float playerBaseSpeed;
            public float playerTurboMultiplier;
            public float playerTurboSpeed;
            public float decisionFrequencyHz;
            public float predictedThreatSeconds;
            public float boundarySteeringDistance;
            public float boundaryInsetPadding;
            public float vehiclePersonCollisionChance;
            public float vehiclePersonAvoidanceDisableSeconds;
            public float vehicleCollisionPairCooldownSeconds;
            public float vehicleNudgeCoefficient;
            public float vehicleMaximumImpulse;
            public float vehicleMaximumFrontSteerDegrees;
            public float vehicleStuckProgressSpeed;
            public float vehicleStuckTriggerSeconds;
            public float vehicleRecoveryReverseSpeed;
            public float vehicleRecoveryMaximumSeconds;
            public float vehicleRecoveryCooldownSeconds;
            public float personGaitCycleMetres;
            public float personGaitBlendSeconds;
            public float personGaitBobMetres;
            public float personGaitLeanDegrees;
            public float personThighSwingDegrees;
            public float personKneeFlexDegrees;
            public string integritySha256;
            public LivingTrafficAgentReceipt[] agents;
        }

        [Serializable]
        internal sealed class LivingTrafficAgentReceipt
        {
            public int coordinatorOrder;
            public int dapaOrdinal;
            public string role;
            public string packageId;
            public string sourceGuid;
            public string sourcePath;
            public string stableInstanceId;
            public string wrapperPath;
            public string runtimeBodyPath;
            public string rigidbodyPath;
            public string visualPivotPath;
            public string motionRigPath;
            public string visualRig;
            public string motionVisualsPath;
            public int wheelBindingCount;
            public int frontWheelBindingCount;
            public int humanoidBoneBindingCount;
            public float cruiseSpeed;
            public float fleeSpeed;
            public float threatEdgeDistance;
            public float threatMemorySeconds;
            public float acceleration;
            public float turnDegreesPerSecond;
            public float probeLookahead;
            public int rewardHalfUnits;
            public float expectedMass;
        }
    }
}
