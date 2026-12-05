using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// ADS-R11: the provenance receipt a macOS Player build must emit, and the pure
    /// validator that checks it. The receipt binds the built runtime assembly to
    /// the exact candidate SHA before manual acceptance. The validator is pure
    /// C# so EditMode tests cover every rejection path without a Player build.
    /// </summary>
    public sealed class AdsPlayerReceipt
    {
        public int SchemaVersion = 1;
        public string CandidateSha;
        public string SourceSha;
        public string UnityVersion;
        public string Platform;
        public bool DevelopmentBuild;
        public string BuildTimestampUtc;
        public string RuntimeAssemblySha256;
        public string[] RequiredTypeNames = Array.Empty<string>();
        public string[] PresentTypeNames = Array.Empty<string>();
        public string ArtifactPath;
        public string[] ArtifactSha256 = Array.Empty<string>();
        /// <summary>SHA-256 over the canonical field tuple — tamper evidence.</summary>
        public string ReceiptDigestSha256;
    }

    public static class AdsPlayerReceiptValidator
    {
        /// <summary>Type names that must be present in the built runtime assembly.</summary>
        public static readonly string[] RequiredTypes =
        {
            "PolarityBrawl.Runtime.RuntimeCollectibleBody",
            "PolarityBrawl.Runtime.CollectibleCaptureGeometry",
            "PolarityBrawl.Runtime.CaptureGeometryLibrary",
            "PolarityBrawl.Runtime.PolarityArenaSession",
            "PolarityBrawl.Runtime.ApertureContactModifier"
        };

        /// <summary>Receipts older than this are stale.</summary>
        public static readonly TimeSpan MaxReceiptAge = TimeSpan.FromHours(72);

        public enum Rejection
        {
            None = 0,
            MissingCandidateSha,
            MalformedCandidateSha,
            CandidateShaMismatch,
            MissingSourceSha,
            MalformedSourceSha,
            MissingUnityVersion,
            WrongPlatform,
            MissingTimestamp,
            MalformedTimestamp,
            StaleBuildTimestamp,
            MissingAssemblyHash,
            MalformedAssemblyHash,
            MissingRequiredTypeName,
            RequiredTypeAbsent,
            MissingArtifactPath,
            MissingArtifactSha,
            MalformedArtifactSha,
            AssemblyHashMismatch,
            MissingReceiptDigest,
            ReceiptTampered,
            SchemaVersionUnsupported
        }

        public sealed class Verdict
        {
            public bool Accepted;
            public Rejection Reason;
            public string Detail;

            public static Verdict Pass() => new Verdict { Accepted = true, Reason = Rejection.None };
            public static Verdict Fail(Rejection reason, string detail) =>
                new Verdict { Accepted = false, Reason = reason, Detail = detail };
        }

        /// <summary>
        /// Canonical digest over every receipt field — recompute mismatch proves
        /// the receipt was tampered after sealing.
        /// </summary>
        public static string ComputeDigest(AdsPlayerReceipt receipt)
        {
            var canonical = string.Join("|",
                receipt.SchemaVersion.ToString(CultureInfo.InvariantCulture),
                receipt.CandidateSha ?? string.Empty,
                receipt.SourceSha ?? string.Empty,
                receipt.UnityVersion ?? string.Empty,
                receipt.Platform ?? string.Empty,
                receipt.DevelopmentBuild ? "1" : "0",
                receipt.BuildTimestampUtc ?? string.Empty,
                receipt.RuntimeAssemblySha256 ?? string.Empty,
                string.Join(",", receipt.RequiredTypeNames ?? Array.Empty<string>()),
                string.Join(",", receipt.PresentTypeNames ?? Array.Empty<string>()),
                receipt.ArtifactPath ?? string.Empty,
                string.Join(",", receipt.ArtifactSha256 ?? Array.Empty<string>()));
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(canonical));
            var b = new StringBuilder(64);
            foreach (var x in bytes) b.Append(x.ToString("x2"));
            return b.ToString();
        }

        /// <summary>Fill in the integrity digest after all other fields are set.</summary>
        public static void Seal(AdsPlayerReceipt receipt)
        {
            receipt.ReceiptDigestSha256 = ComputeDigest(receipt);
        }

        /// <summary>
        /// Validate a receipt against an expected candidate SHA. Returns the first
        /// rejection found; <see cref="Rejection.None"/> on pass. When
        /// <paramref name="utcNow"/> is provided the build timestamp is checked for
        /// staleness (older than <see cref="MaxReceiptAge"/> or in the future).
        /// When <paramref name="expectedAssemblySha256"/> is provided the receipt's
        /// runtime assembly hash must equal it.
        /// </summary>
        public static Verdict Validate(AdsPlayerReceipt receipt, string expectedCandidateSha,
            string expectedAssemblySha256 = null, DateTime? utcNow = null)
        {
            if (receipt == null)
                return Verdict.Fail(Rejection.MissingCandidateSha, "receipt is null");
            if (receipt.SchemaVersion != 1)
                return Verdict.Fail(Rejection.SchemaVersionUnsupported,
                    $"schema {receipt.SchemaVersion}");
            // Integrity first: a tampered receipt cannot be trusted for any field check.
            if (string.IsNullOrEmpty(receipt.ReceiptDigestSha256))
                return Verdict.Fail(Rejection.MissingReceiptDigest, "no digest");
            if (!string.Equals(receipt.ReceiptDigestSha256, ComputeDigest(receipt),
                    StringComparison.OrdinalIgnoreCase))
                return Verdict.Fail(Rejection.ReceiptTampered,
                    "digest does not match receipt fields");
            if (string.IsNullOrEmpty(receipt.CandidateSha))
                return Verdict.Fail(Rejection.MissingCandidateSha, "empty candidateSha");
            if (!IsGitSha(receipt.CandidateSha))
                return Verdict.Fail(Rejection.MalformedCandidateSha, receipt.CandidateSha);
            if (!string.IsNullOrEmpty(expectedCandidateSha) &&
                !string.Equals(receipt.CandidateSha, expectedCandidateSha, StringComparison.OrdinalIgnoreCase))
                return Verdict.Fail(Rejection.CandidateShaMismatch,
                    $"receipt {receipt.CandidateSha} != expected {expectedCandidateSha}");
            if (string.IsNullOrEmpty(receipt.SourceSha))
                return Verdict.Fail(Rejection.MissingSourceSha, "empty sourceSha");
            if (!IsGitSha(receipt.SourceSha))
                return Verdict.Fail(Rejection.MalformedSourceSha, receipt.SourceSha);
            if (string.IsNullOrEmpty(receipt.UnityVersion))
                return Verdict.Fail(Rejection.MissingUnityVersion, "empty unityVersion");
            if (!string.Equals(receipt.Platform, "OSXPlayer", StringComparison.Ordinal) &&
                !string.Equals(receipt.Platform, "StandaloneOSX", StringComparison.Ordinal))
                return Verdict.Fail(Rejection.WrongPlatform, receipt.Platform);
            if (string.IsNullOrEmpty(receipt.BuildTimestampUtc))
                return Verdict.Fail(Rejection.MissingTimestamp, "empty timestamp");
            if (!DateTimeOffset.TryParse(receipt.BuildTimestampUtc,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var builtAt))
                return Verdict.Fail(Rejection.MalformedTimestamp, receipt.BuildTimestampUtc);
            if (utcNow.HasValue)
            {
                if (builtAt > utcNow.Value.AddHours(1))
                    return Verdict.Fail(Rejection.StaleBuildTimestamp,
                        $"build timestamp {receipt.BuildTimestampUtc} is in the future");
                if (utcNow.Value - builtAt.UtcDateTime > MaxReceiptAge)
                    return Verdict.Fail(Rejection.StaleBuildTimestamp,
                        $"receipt older than {MaxReceiptAge.TotalHours}h");
            }
            if (string.IsNullOrEmpty(receipt.RuntimeAssemblySha256))
                return Verdict.Fail(Rejection.MissingAssemblyHash, "empty assembly hash");
            if (!IsSha256(receipt.RuntimeAssemblySha256))
                return Verdict.Fail(Rejection.MalformedAssemblyHash,
                    receipt.RuntimeAssemblySha256);
            if (!string.IsNullOrEmpty(expectedAssemblySha256) &&
                !string.Equals(receipt.RuntimeAssemblySha256, expectedAssemblySha256,
                    StringComparison.OrdinalIgnoreCase))
                return Verdict.Fail(Rejection.AssemblyHashMismatch,
                    $"assembly {receipt.RuntimeAssemblySha256} != expected {expectedAssemblySha256}");
            if (receipt.RequiredTypeNames == null || receipt.RequiredTypeNames.Length == 0)
                return Verdict.Fail(Rejection.MissingRequiredTypeName, "empty required list");
            foreach (var required in RequiredTypes)
            {
                if (!receipt.RequiredTypeNames.Contains(required))
                    return Verdict.Fail(Rejection.MissingRequiredTypeName,
                        $"required list omits {required}");
                if (receipt.PresentTypeNames == null ||
                    !receipt.PresentTypeNames.Contains(required))
                    return Verdict.Fail(Rejection.RequiredTypeAbsent,
                        $"type absent in built assembly: {required}");
            }
            if (string.IsNullOrEmpty(receipt.ArtifactPath))
                return Verdict.Fail(Rejection.MissingArtifactPath, "empty artifact path");
            // Incomplete manifest: every listed artifact hash must be a real SHA-256.
            if (receipt.ArtifactSha256 == null || receipt.ArtifactSha256.Length == 0)
                return Verdict.Fail(Rejection.MissingArtifactSha,
                    "artifact path present but no artifact hashes");
            foreach (var hash in receipt.ArtifactSha256)
            {
                if (string.IsNullOrEmpty(hash) || !IsSha256(hash))
                    return Verdict.Fail(Rejection.MalformedArtifactSha,
                        hash ?? "null");
            }
            return Verdict.Pass();
        }

        private static bool IsGitSha(string value)
        {
            return value != null && value.Length == 40 && value.All(Uri.IsHexDigit);
        }

        private static bool IsSha256(string value)
        {
            return value != null && value.Length == 64 && value.All(Uri.IsHexDigit);
        }
    }
}
