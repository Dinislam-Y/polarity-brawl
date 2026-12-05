using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Editor.CityMaps
{
    /// <summary>
    /// A manually started, read-only journal of real Editor play. Never supplies input,
    /// advances physics, changes score/poses or asserts a result. PNG requests and samples
    /// have explicit times; missing frames and sampling gaps must remain visible in evidence.
    /// </summary>
    public sealed class CityManualPlayObservation : EditorWindow
    {
        private static StreamWriter journal;
        private static string directory;
        private static double nextSample;
        private static int sample;
        private static string pendingFrame;
        private static Observation lastObservation;
        private Vector2 scroll;

        [MenuItem("Polarity Brawl/City Maps/Observe Manual Play")]
        public static void Open() => GetWindow<CityManualPlayObservation>("Manual Play");

        [MenuItem("Polarity Brawl/City Maps/Start Manual Play Journal %#j")]
        public static void StartJournal()
        {
            if (!EditorApplication.isPlaying || journal != null) return;
            directory = Path.GetFullPath(Path.Combine(Application.dataPath,
                "../../artifacts/city-object-balance/manual",
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6)));
            Directory.CreateDirectory(directory);
            journal = new StreamWriter(Path.Combine(directory, "timeline.jsonl"));
            journal.AutoFlush = true;
            File.WriteAllText(Path.Combine(directory, "README.txt"),
                "Manual Unity Editor observation. No automated inputs or assertions.\n" +
                "PNG files are real Game-view capture requests at up to 10 Hz, not static re-renders.\n" +
                "Each row is sampled before its screenshot request; rendering occurs subsequently.\n" +
                "Actual frame files and timestamp gaps must be audited; no gap may be hidden.\n" +
                "No audio is recorded. Recording adds file I/O overhead; it is not performance evidence.\n" +
                "Bind the exact Git revision and source hashes externally before using as immutable evidence.\n");
            sample = 0;
            pendingFrame = null;
            nextSample = 0;
            RenderPipelineManager.endFrameRendering += Record;
            EditorApplication.playModeStateChanged += PlayStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload += StopJournal;
            Debug.Log("PB CITY manual journal started: " + directory);
        }

        [MenuItem("Polarity Brawl/City Maps/Stop Manual Play Journal %#k")]
        public static void StopJournal()
        {
            if (journal == null) return;
            RenderPipelineManager.endFrameRendering -= Record;
            EditorApplication.playModeStateChanged -= PlayStateChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= StopJournal;
            journal.Dispose();
            journal = null;
            Debug.Log("PB CITY manual journal stopped: " + directory);
        }

        private static void PlayStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) StopJournal();
        }

        private static void Record(ScriptableRenderContext context, Camera[] cameras)
        {
            if (journal == null || !EditorApplication.isPlaying ||
                EditorApplication.timeSinceStartup < nextSample) return;
            var follow = FindFirstObjectByType<ArenaFollowCamera>();
            var camera = follow != null ? follow.GameplayCamera : null;
            if (camera == null || !cameras.Contains(camera)) return;
            // Never queue a later request over a screenshot that the Game view has not produced.
            if (pendingFrame != null && !File.Exists(pendingFrame)) return;
            nextSample = EditorApplication.timeSinceStartup + 0.1;
            try
            {
                var row = Observe(camera);
                row.sample = sample++;
                row.image = $"frame-{row.sample:D06}.png";
                journal.WriteLine(JsonUtility.ToJson(row));
                lastObservation = row;
                pendingFrame = Path.Combine(directory, row.image);
                ScreenCapture.CaptureScreenshot(pendingFrame);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                StopJournal();
            }
        }

        private static Observation Observe(Camera camera)
        {
            var session = FindFirstObjectByType<PolarityArenaSession>();
            var events = EventSystem.current;
            var row = new Observation
            {
                utc = DateTime.UtcNow.ToString("O"), editorTime = EditorApplication.timeSinceStartup,
                frame = Time.frameCount, gameTime = Time.time, timeScale = Time.timeScale,
                scene = SceneManager.GetActiveScene().path, focused = Application.isFocused,
                width = camera.pixelWidth, height = camera.pixelHeight, pointer = Input.mousePosition,
                mouseHeld = Input.GetMouseButton(0), mouseDown = Input.GetMouseButtonDown(0),
                mouseUp = Input.GetMouseButtonUp(0), axes = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")),
                selectedUi = events != null && events.currentSelectedGameObject != null
                    ? events.currentSelectedGameObject.name : "",
                pointerOverUi = events != null && events.IsPointerOverGameObject(),
                eventModule = events != null && events.currentInputModule != null
                    ? events.currentInputModule.GetType().Name : ""
            };
            if (session == null) return row;
            row.presentation = session.PresentationState.ToString();
            row.profile = session.GrowthProfile.ToString();
            row.scoreHalfUnits = session.ScoreHalfUnits;
            row.commits = session.SuccessfulScoreCommitCount;
            row.level = session.Snapshot.level;
            row.rim = session.VisualDiameter;
            row.opening = session.VisibleOpeningDiameter;
            row.intent = session.MoveIntent;
            row.position = session.AperturePosition;
            row.holeScreen = camera != null ? camera.WorldToScreenPoint(row.position) : Vector3.zero;
            row.boost = session.BoostActive;
            row.bodies = session.CollectibleBodies.Where(body => body != null).Select(body => new BodyObservation
            {
                id = body.StableInstanceId, state = body.State.ToString(), generation = body.Generation,
                active = body.gameObject.activeSelf, committed = body.ScoreCommitted,
                position = body.transform.position, rotation = body.transform.rotation,
                velocity = body.Body != null ? body.Body.linearVelocity : Vector3.zero,
                angularVelocity = body.Body != null ? body.Body.angularVelocity : Vector3.zero,
                mass = body.Body != null ? body.Body.mass : 0,
                kinematic = body.Body != null && body.Body.isKinematic
            }).ToArray();
            return row;
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("Read-only observation of manual Editor play. No inputs, score, physics or poses are changed. Frames have real timestamps; recording has no audio.", MessageType.Info);
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying))
            {
                if (GUILayout.Button(journal == null ? "Start journal (Cmd Shift J)" : "Stop journal (Cmd Shift K)"))
                {
                    if (journal == null) StartJournal(); else StopJournal();
                }
            }
            if (directory != null) EditorGUILayout.SelectableLabel(directory, GUILayout.Height(40));
            if (!EditorApplication.isPlaying || lastObservation == null) return;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            // Keep the complete body samples in the journal, without overwhelming this panel.
            var bodySamples = lastObservation.bodies;
            lastObservation.bodies = Array.Empty<BodyObservation>();
            EditorGUILayout.SelectableLabel(JsonUtility.ToJson(lastObservation, true), GUILayout.MinHeight(950));
            lastObservation.bodies = bodySamples;
            EditorGUILayout.EndScrollView();
        }

        [Serializable]
        private sealed class Observation
        {
            public int sample, frame, width, height, scoreHalfUnits, commits, level;
            public string utc, scene, image, presentation, profile, selectedUi, eventModule;
            public double editorTime;
            public float gameTime, timeScale, rim, opening;
            public bool focused, mouseHeld, mouseDown, mouseUp, pointerOverUi, boost;
            public Vector2 axes, intent;
            public Vector3 pointer, holeScreen, position;
            public BodyObservation[] bodies;
        }

        [Serializable]
        private sealed class BodyObservation
        {
            public string id, state;
            public int generation;
            public bool active, committed, kinematic;
            public float mass;
            public Vector3 position, velocity, angularVelocity;
            public Quaternion rotation;
        }
    }
}
