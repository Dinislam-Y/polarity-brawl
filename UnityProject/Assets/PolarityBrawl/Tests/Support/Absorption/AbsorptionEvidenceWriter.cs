using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEngine;

namespace PolarityBrawl.Tests.Absorption
{
    /// <summary>
    /// Writes scenario evidence under <c>PB_ADS_REGRESSION_EVIDENCE</c>. All methods
    /// no-op when the variable is unset so CI runs without evidence dirs stay clean.
    /// </summary>
    public sealed class AbsorptionEvidenceWriter
    {
        private static readonly List<AbsorptionEvidenceWriter> pendingResults =
            new List<AbsorptionEvidenceWriter>();
        private static readonly List<string> topLevelEvents = new List<string>(256);

        private readonly string scenarioId;
        private readonly string scenarioDir;
        private readonly List<string> fixtureJsons = new List<string>(4);
        private readonly List<AbsorptionTrajectoryRecorder> heldTrajectories =
            new List<AbsorptionTrajectoryRecorder>(2);
        private readonly List<AbsorptionLifecycleObserver> heldObservers =
            new List<AbsorptionLifecycleObserver>(2);
        private readonly HashSet<string> writtenFiles = new HashSet<string>();
        private bool resultWritten;
        private bool plainFixtureWritten;

        public static string Root => Environment.GetEnvironmentVariable("PB_ADS_REGRESSION_EVIDENCE");
        public static bool Enabled => !string.IsNullOrEmpty(Root);

        public AbsorptionEvidenceWriter(string scenarioId)
        {
            this.scenarioId = scenarioId;
            if (!Enabled) return;
            scenarioDir = Path.Combine(Root, "scenarios", scenarioId);
            Directory.CreateDirectory(scenarioDir);
            pendingResults.Add(this);
        }

        /// <summary>
        /// Called from UnityTearDown: flush any recorded-but-unwritten trajectory,
        /// events and fixture evidence, then give every unfinished scenario a fail
        /// result so the bundle always carries a verdict. Also emits the top-level
        /// events.csv aggregate across all scenarios.
        /// </summary>
        public static void FlushUnfinishedResults()
        {
            foreach (var writer in pendingResults)
            {
                writer.FlushHeld();
                if (writer.resultWritten) continue;
                writer.WriteResult(ResultJson(writer.scenarioId, "fail", null,
                    "scenario did not reach its pass marker — see test XML"));
            }
            pendingResults.Clear();
            if (Enabled && topLevelEvents.Count > 0)
            {
                var rows = new List<string>(topLevelEvents.Count + 1)
                    { "scenario,time,kind,detail,scoreHalfUnits,generation" };
                rows.AddRange(topLevelEvents);
                File.WriteAllLines(Path.Combine(Root, "events.csv"), rows);
            }
        }

        public string ScenarioDir => scenarioDir;

        /// <summary>
        /// Register live recorders/observers whose data must still reach the bundle
        /// if the scenario aborts before its tail writes run.
        /// </summary>
        public void Hold(AbsorptionTrajectoryRecorder recorder,
            AbsorptionLifecycleObserver observer)
        {
            if (recorder != null && !heldTrajectories.Contains(recorder))
                heldTrajectories.Add(recorder);
            if (observer != null && !heldObservers.Contains(observer))
                heldObservers.Add(observer);
        }

        public void WriteFixture(string json, string name = null)
        {
            if (!Enabled) return;
            fixtureJsons.Add(json);
            if (name == null)
            {
                plainFixtureWritten = true;
                Write("fixture.json", json);
            }
            else
            {
                Write($"fixture-{name}.json", json);
            }
        }

        /// <summary>
        /// The schema names fixture.json per scenario; multi-fixture scenarios write
        /// named fixture-*.json proofs plus this aggregate index.
        /// </summary>
        private void WriteFixtureIndex()
        {
            if (!Enabled || plainFixtureWritten || fixtureJsons.Count == 0) return;
            var b = new System.Text.StringBuilder(256);
            b.Append("{\"scenario\":\"").Append(Escape(scenarioId)).Append("\",\"fixtures\":[");
            for (var i = 0; i < fixtureJsons.Count; i++)
            {
                if (i > 0) b.Append(',');
                b.Append(fixtureJsons[i]);
            }
            b.Append("]}");
            Write("fixture.json", b.ToString());
        }

        public void WriteResult(string json)
        {
            FlushHeld();
            Write("result.json", json);
            resultWritten = true;
        }
        public void WriteTrajectory(List<string> csvLines) => WriteLines("trajectory.csv", csvLines);
        public void WriteEvents(List<string> csvLines)
        {
            WriteLines("events.csv", csvLines);
            if (!Enabled || csvLines == null) return;
            for (var i = 1; i < csvLines.Count; i++)
                topLevelEvents.Add(scenarioId + "," + csvLines[i]);
        }
        public void WriteLines(string name, List<string> lines)
        {
            if (!Enabled || lines == null) return;
            File.WriteAllLines(Path.Combine(scenarioDir, name), lines);
            writtenFiles.Add(name);
        }
        public void Write(string name, string content)
        {
            if (!Enabled || content == null) return;
            File.WriteAllText(Path.Combine(scenarioDir, name), content);
            writtenFiles.Add(name);
        }

        /// <summary>Top-level bundle files (object-counts.csv, memory-stability.json).</summary>
        public void WriteTopLevel(string name, List<string> lines)
        {
            if (!Enabled || lines == null) return;
            File.WriteAllLines(Path.Combine(Root, name), lines);
        }

        public void WriteTopLevelText(string name, string content)
        {
            if (!Enabled || content == null) return;
            File.WriteAllText(Path.Combine(Root, name), content);
        }

        private void FlushHeld()
        {
            if (!Enabled) return;
            if (!writtenFiles.Contains("trajectory.csv") && heldTrajectories.Count > 0)
                WriteTrajectory(MergeCsv(heldTrajectories.Select(r => r.ToCsvLines())));
            if (!writtenFiles.Contains("events.csv") && heldObservers.Count > 0)
                WriteEvents(MergeCsv(heldObservers.Select(o => o.EventsCsvLines())));
            WriteFixtureIndex();
        }

        private static List<string> MergeCsv(IEnumerable<List<string>> sources)
        {
            var merged = new List<string>();
            var header = false;
            foreach (var source in sources)
            {
                if (source == null || source.Count == 0) continue;
                if (!header) { merged.Add(source[0]); header = true; }
                for (var i = 1; i < source.Count; i++) merged.Add(source[i]);
            }
            return merged;
        }

        /// <summary>Technical state frame through the production gameplay camera.
        /// Skipped under -nographics: the graphics-required pass captures real frames.</summary>
        public void CaptureFrame(ArenaFollowCamera follow, string name, int width = 1440, int height = 900)
        {
            if (!Enabled || follow == null) return;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return;
            follow.ApplyResponsiveFraming(width, height, true);
            var camera = follow.GameplayCamera;
            if (camera == null) return;
            var rt = RenderTexture.GetTemporary(width, height, 24);
            var old = camera.targetTexture;
            var active = RenderTexture.active;
            var aspect = camera.aspect;
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = rt;
                camera.aspect = (float)width / height;
                camera.Render();
                RenderTexture.active = rt;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(scenarioDir, "technical-frame-" + name + ".png"),
                    pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = old;
                camera.aspect = aspect;
                RenderTexture.active = active;
                UnityEngine.Object.Destroy(pixels);
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        public static string ResultJson(string scenarioId, string verdict,
            IEnumerable<KeyValuePair<string, string>> facts, string failureReason)
        {
            var b = new System.Text.StringBuilder(512);
            b.Append("{\"scenario\":\"").Append(scenarioId).Append("\",");
            b.Append("\"verdict\":\"").Append(verdict).Append("\",");
            b.Append("\"failureReason\":")
                .Append(failureReason == null ? "null" : "\"" + Escape(failureReason) + "\"")
                .Append(',');
            b.Append("\"facts\":{");
            var first = true;
            foreach (var pair in facts ?? Enumerable.Empty<KeyValuePair<string, string>>())
            {
                if (!first) b.Append(',');
                first = false;
                b.Append('"').Append(Escape(pair.Key)).Append("\":\"").Append(Escape(pair.Value)).Append('"');
            }
            b.Append("}}");
            return b.ToString();
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty)
                .Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\n", "\\n").Replace("\r", "\\r");
        }
    }
}
