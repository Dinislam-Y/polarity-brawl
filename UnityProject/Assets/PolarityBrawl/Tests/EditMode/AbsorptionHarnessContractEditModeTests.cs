using System;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Tests.Absorption;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>
    /// Pure-contract coverage for the maintained absorption harness: the scenario
    /// catalogue, the ADS-R11 receipt validator, and CSV serialisers. These tests
    /// run without a scene, a physics world, or a Player build.
    /// </summary>
    public sealed class AbsorptionHarnessContractEditModeTests
    {
        [Test]
        public void Catalogue_DefinesAllRequiredScenarios_UniqueIds()
        {
            var ids = AbsorptionScenarioCatalogue.All.Select(s => s.Id).ToArray();
            var expected = Enumerable.Range(1, 11).Select(i => $"ADS-R{i:D2}").ToArray();
            Assert.That(ids.OrderBy(x => x), Is.EqualTo(expected.OrderBy(x => x)),
                "catalogue must define ADS-R01..ADS-R11 exactly once each");
            Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Length), "duplicate scenario ids");
        }

        [Test]
        public void Catalogue_EveryScenario_HasSceneBudgetAndTitle()
        {
            foreach (var s in AbsorptionScenarioCatalogue.All)
            {
                Assert.That(s.ScenePath, Does.StartWith("Assets/PolarityBrawl/Scenes/"),
                    $"{s.Id}: scene path must be a production scene");
                Assert.That(s.Title, Is.Not.Null.And.Not.Empty, $"{s.Id}: missing title");
                if (!s.PlayerProofOnly)
                    Assert.That(s.BudgetSeconds, Is.GreaterThan(0f).And.LessThanOrEqualTo(120f),
                        $"{s.Id}: budget must be positive and bounded");
                Assert.That(s.FixtureIds, Is.Not.Null, $"{s.Id}: fixture list");
            }
        }

        [Test]
        public void Catalogue_OnlyR11_IsPlayerProofOnly()
        {
            var playerOnly = AbsorptionScenarioCatalogue.All.Where(s => s.PlayerProofOnly).ToArray();
            Assert.That(playerOnly.Length, Is.EqualTo(1));
            Assert.That(playerOnly[0].Id, Is.EqualTo("ADS-R11"));
            Assert.That(AbsorptionScenarioCatalogue.RunnableInEditor().Count(),
                Is.EqualTo(10));
        }

        [Test]
        public void Catalogue_ById_ResolvesEveryScenario()
        {
            foreach (var s in AbsorptionScenarioCatalogue.All)
                Assert.That(AbsorptionScenarioCatalogue.ById(s.Id), Is.SameAs(s));
            Assert.That(AbsorptionScenarioCatalogue.ById("ADS-R99"), Is.Null);
        }

        private static AdsPlayerReceipt ValidReceipt()
        {
            var receipt = new AdsPlayerReceipt
            {
                CandidateSha = new string('a', 40),
                SourceSha = new string('b', 40),
                UnityVersion = "6000.3.22f1",
                Platform = "OSXPlayer",
                DevelopmentBuild = false,
                BuildTimestampUtc = "2026-01-01T00:00:00Z",
                RuntimeAssemblySha256 = new string('c', 64),
                RequiredTypeNames = AdsPlayerReceiptValidator.RequiredTypes.ToArray(),
                PresentTypeNames = AdsPlayerReceiptValidator.RequiredTypes.ToArray(),
                ArtifactPath = "Builds/macOS/PolarityBrawl.app",
                ArtifactSha256 = new[] { new string('d', 64) }
            };
            AdsPlayerReceiptValidator.Seal(receipt);
            return receipt;
        }

        [Test]
        public void ReceiptValidator_AcceptsValidReceipt()
        {
            var verdict = AdsPlayerReceiptValidator.Validate(ValidReceipt(), new string('a', 40));
            Assert.That(verdict.Accepted, Is.True, verdict.Detail);
            Assert.That(verdict.Reason, Is.EqualTo(AdsPlayerReceiptValidator.Rejection.None));
        }

        [Test]
        public void ReceiptValidator_RejectsCandidateShaMismatch()
        {
            var verdict = AdsPlayerReceiptValidator.Validate(ValidReceipt(), new string('f', 40));
            Assert.That(verdict.Accepted, Is.False);
            Assert.That(verdict.Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.CandidateShaMismatch));
        }

        [Test]
        public void ReceiptValidator_RejectsMissingAndMalformedSourceSha()
        {
            var receipt = ValidReceipt();
            receipt.SourceSha = null;
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingSourceSha));
            receipt = ValidReceipt();
            receipt.SourceSha = "xyz";
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MalformedSourceSha));
        }

        [Test]
        public void ReceiptValidator_RejectsMissingVersionAndTimestamp()
        {
            var receipt = ValidReceipt();
            receipt.UnityVersion = "";
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingUnityVersion));
            receipt = ValidReceipt();
            receipt.BuildTimestampUtc = null;
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingTimestamp));
            receipt = ValidReceipt();
            receipt.BuildTimestampUtc = "not-a-date";
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MalformedTimestamp));
        }

        [Test]
        public void ReceiptValidator_RejectsStaleAndFutureTimestamps()
        {
            var now = new System.DateTime(2026, 6, 1, 0, 0, 0, System.DateTimeKind.Utc);
            var receipt = ValidReceipt();
            receipt.BuildTimestampUtc =
                now.Subtract(System.TimeSpan.FromHours(200)).ToString("O");
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null, utcNow: now).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.StaleBuildTimestamp));
            receipt = ValidReceipt();
            receipt.BuildTimestampUtc =
                now.Add(System.TimeSpan.FromHours(5)).ToString("O");
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null, utcNow: now).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.StaleBuildTimestamp));
        }

        [Test]
        public void ReceiptValidator_RejectsMissingArtifactPathAndIncompleteManifest()
        {
            var receipt = ValidReceipt();
            receipt.ArtifactPath = null;
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingArtifactPath));
            receipt = ValidReceipt();
            receipt.ArtifactSha256 = System.Array.Empty<string>();
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingArtifactSha));
            receipt = ValidReceipt();
            receipt.ArtifactSha256 = new[] { "bad" };
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MalformedArtifactSha));
        }

        [Test]
        public void ReceiptValidator_RejectsMissingAssemblyHash()
        {
            var receipt = ValidReceipt();
            receipt.RuntimeAssemblySha256 = null;
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingAssemblyHash));
        }

        [Test]
        public void ReceiptValidator_RejectsNullAndEmptyReceipt()
        {
            Assert.That(AdsPlayerReceiptValidator.Validate(null, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingCandidateSha));
            var receipt = ValidReceipt();
            receipt.CandidateSha = "";
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingCandidateSha));
        }

        [Test]
        public void ReceiptValidator_RejectsMalformedSha()
        {
            var receipt = ValidReceipt();
            receipt.CandidateSha = "not-a-sha";
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MalformedCandidateSha));
            receipt = ValidReceipt();
            receipt.RuntimeAssemblySha256 = new string('c', 63);
            AdsPlayerReceiptValidator.Seal(receipt);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MalformedAssemblyHash));
        }

        [Test]
        public void ReceiptValidator_RejectsNonMacPlatform()
        {
            var receipt = ValidReceipt();
            receipt.Platform = "WebGLPlayer";
            AdsPlayerReceiptValidator.Seal(receipt);
            var verdict = AdsPlayerReceiptValidator.Validate(receipt, null);
            Assert.That(verdict.Reason, Is.EqualTo(AdsPlayerReceiptValidator.Rejection.WrongPlatform));
        }

        [Test]
        public void ReceiptValidator_RejectsMissingOrAbsentRequiredType()
        {
            var receipt = ValidReceipt();
            receipt.RequiredTypeNames = receipt.RequiredTypeNames.Skip(1).ToArray();
            AdsPlayerReceiptValidator.Seal(receipt);
            var verdict = AdsPlayerReceiptValidator.Validate(receipt, null);
            Assert.That(verdict.Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingRequiredTypeName));

            receipt = ValidReceipt();
            receipt.PresentTypeNames = receipt.PresentTypeNames.Skip(1).ToArray();
            AdsPlayerReceiptValidator.Seal(receipt);
            verdict = AdsPlayerReceiptValidator.Validate(receipt, null);
            Assert.That(verdict.Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.RequiredTypeAbsent));
        }

        [Test]
        public void ReceiptValidator_RejectsUnsupportedSchema()
        {
            var receipt = ValidReceipt();
            receipt.SchemaVersion = 2;
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.SchemaVersionUnsupported));
        }

        [Test]
        public void ReceiptValidator_RejectsAssemblyHashMismatch()
        {
            var receipt = ValidReceipt();
            var verdict = AdsPlayerReceiptValidator.Validate(receipt, null,
                expectedAssemblySha256: new string('e', 64));
            Assert.That(verdict.Accepted, Is.False);
            Assert.That(verdict.Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.AssemblyHashMismatch));
        }

        [Test]
        public void ReceiptValidator_RejectsMissingReceiptDigest()
        {
            var receipt = ValidReceipt();
            receipt.ReceiptDigestSha256 = null;
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.MissingReceiptDigest));
        }

        [Test]
        public void ReceiptValidator_RejectsTamperedReceipt()
        {
            // Flip a field with no dedicated check and keep the stale digest —
            // only the recompute catches this tamper.
            var receipt = ValidReceipt();
            receipt.DevelopmentBuild = true;
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.ReceiptTampered));
            // A forged digest string that does not match the fields also fails.
            receipt = ValidReceipt();
            receipt.ReceiptDigestSha256 = new string('f', 64);
            Assert.That(AdsPlayerReceiptValidator.Validate(receipt, null).Reason,
                Is.EqualTo(AdsPlayerReceiptValidator.Rejection.ReceiptTampered));
        }

        [Test]
        public void ReceiptValidator_RequiredTypes_AreRuntimeCaptureTypes()
        {
            Assert.That(AdsPlayerReceiptValidator.RequiredTypes,
                Has.Some.Contains("RuntimeCollectibleBody"));
            Assert.That(AdsPlayerReceiptValidator.RequiredTypes,
                Has.Some.Contains("CollectibleCaptureGeometry"));
            Assert.That(AdsPlayerReceiptValidator.RequiredTypes,
                Has.Some.Contains("PolarityArenaSession"));
            foreach (var t in AdsPlayerReceiptValidator.RequiredTypes)
                Assert.That(t, Does.StartWith("PolarityBrawl."),
                    $"required type {t} must be a project runtime type");
        }

        [Test]
        public void TrajectorySample_CsvRow_MatchesHeaderColumnCount()
        {
            var sample = new AbsorptionTrajectorySample
            {
                Time = 1.5f,
                FixedStep = 7,
                StableId = "city.car.1",
                Generation = 2,
                Position = new UnityEngine.Vector3(1, 2, 3),
                Rotation = UnityEngine.Quaternion.identity,
                LinearVelocity = new UnityEngine.Vector3(0, -9.8f, 0),
                AngularVelocity = UnityEngine.Vector3.zero,
                CentreOfMassWorld = new UnityEngine.Vector3(1, 2.5f, 3),
                SupportState = "rim",
                CaptureState = Core.CaptureLifecycleState.Falling,
                VisibleMinY = 1f,
                VisibleMaxY = 3f,
                AperturePosition = new UnityEngine.Vector3(4, 0, 5),
                SolidRadius = 1.2f,
                CaptureRadius = 2f,
                ScoreHalfUnits = 4,
                ScoreEventCount = 1,
                Pooled = false,
                Active = true
            };
            var row = sample.ToCsvRow();
            var headerCount = AbsorptionTrajectorySample.CsvHeader.Split(',').Length;
            var rowCount = row.Split(',').Length;
            Assert.That(rowCount, Is.EqualTo(headerCount),
                $"row has {rowCount} columns, header has {headerCount}");
        }

        [Test]
        public void MemoryProbe_CsvRow_MatchesHeaderColumnCount()
        {
            var s = new AbsorptionMemoryStabilityProbe.Snapshot
            {
                FixedTime = 40f,
                ManagedUsedBytes = 1000,
                MonoUsedBytes = 2000,
                MonoHeapBytes = 3000,
                TotalAllocatedBytes = 4000,
                TotalReservedBytes = 5000,
                SceneObjects = 10,
                SceneComponents = 20
            };
            var row = AbsorptionMemoryStabilityProbe.ToCsvRow(s);
            Assert.That(row.Split(',').Length,
                Is.EqualTo(AbsorptionMemoryStabilityProbe.CsvHeader.Split(',').Length));
        }

        [Test]
        public void MemoryProbe_DiffLines_ContainsAllMetrics()
        {
            var a = new AbsorptionMemoryStabilityProbe.Snapshot { ManagedUsedBytes = 100 };
            var b = new AbsorptionMemoryStabilityProbe.Snapshot { ManagedUsedBytes = 250 };
            var rows = AbsorptionMemoryStabilityProbe.DiffLines(a, b);
            Assert.That(rows.Count, Is.GreaterThan(20));
            var managed = rows.First(r => r.StartsWith("managedUsed,"));
            Assert.That(managed, Is.EqualTo("managedUsed,100,250,150"));
        }

        [Test]
        public void LifecycleObserver_EventsCsv_HasHeader()
        {
            var observer = new AbsorptionLifecycleObserver();
            var rows = observer.EventsCsvLines();
            Assert.That(rows[0], Is.EqualTo("time,kind,detail,scoreHalfUnits,generation"));
        }
    }
}
