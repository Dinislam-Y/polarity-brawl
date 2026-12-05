using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class ProductionCapturePathSourceGuardTests
    {
        [Test]
        public void PlayerFacingCaptureProofContainsNoFixtureAuthority()
        {
            var path = Path.Combine(Application.dataPath,
                "PolarityBrawl/Tests/PlayMode/ProductionCapturePathPlayModeTests.cs");
            AssertProductionOnly(path);
        }

        [Test]
        public void PhysicalReplenishmentProofContainsNoBodyOrPositionFixtureAuthority()
        {
            var path = Path.Combine(Application.dataPath,
                "PolarityBrawl/Tests/PlayMode/ProductionReplenishmentPathPlayModeTests.cs");
            AssertProductionOnly(path);
        }

        [Test]
        public void ProductionLifecycleKeepsOutsideSupportAndUsesGeometryInsteadOfScalarEligibility()
        {
            var sessionPath = Path.Combine(Application.dataPath,
                "PolarityBrawl/Runtime/Gameplay/PolarityArenaSession.cs");
            var modifierPath = Path.Combine(Application.dataPath,
                "PolarityBrawl/Runtime/Gameplay/ApertureContactModifier.cs");
            var sessionSource = File.ReadAllText(sessionPath);
            var modifierSource = File.ReadAllText(modifierPath);

            Assert.That(sessionSource, Does.Not.Contain("Physics.IgnoreCollision"),
                "The production lifecycle must never disable the body's complete floor collision.");
            Assert.That(sessionSource, Does.Not.Contain("bounds.center.y < supportTopY"),
                "Center-only commit can score while a tall object's crown remains above the floor.");
            Assert.That(sessionSource, Does.Contain("bounds.max.y <= supportTopY - ProductionCaptureCommitTopClearance"));
            Assert.That(sessionSource, Does.Contain("IsFullyInsideAperture"));
            Assert.That(modifierSource, Does.Not.Contain("IsCaptureEligible("),
                "Scalar progression metadata must not prevent a narrow base from entering the opening.");
            Assert.That(modifierSource, Does.Contain("CapturePolicy.PhysicalAperture"));
            Assert.That(modifierSource, Does.Contain("pair.IgnoreContact(contactIndex)"));
        }

        private static void AssertProductionOnly(string path)
        {
            var source = File.ReadAllText(path);
            var forbiddenPatterns = new[]
            {
                @"\.\s*(?:WakeUp|Sleep|TransitionTo|Pool|SetActive|SetPositionAndRotation)\s*\(",
                @"\bSetAperture\w*ForValidation\s*\(",
                @"\.\s*(?:position|rotation|linearVelocity|angularVelocity|isKinematic|useGravity)\s*=",
                @"\b(?:System\.)?Reflection\b|\bGetMethod\s*\(|\bGetField\s*\(|\.\s*Invoke\s*\(",
                @"\bSerializedObject\b|\.\s*SendMessage\s*\("
            };

            foreach (var pattern in forbiddenPatterns)
                Assert.That(Regex.IsMatch(source, pattern, RegexOptions.CultureInvariant), Is.False,
                    $"Production proof contains fixture authority matching /{pattern}/ in {Path.GetFileName(path)}.");

            var sessionCalls = Regex.Matches(source, @"\bsession\s*\.\s*(?<method>[A-Za-z_]\w*)\s*\(")
                .Cast<Match>().Select(match => match.Groups["method"].Value).Distinct().ToArray();
            var allowedSessionCalls = new[] { "RestartSession", "SetMoveIntentOverride", "ClearMoveIntentOverride" };
            Assert.That(sessionCalls.Except(allowedSessionCalls), Is.Empty,
                "Production proofs may drive only restart and the ordinary movement-intent seam.");
            Assert.That(source, Does.Not.Contain("PolarityBrawl.Editor"));
        }
    }
}
