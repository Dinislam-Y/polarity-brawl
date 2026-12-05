using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Task-owned Editor execution only. No Player build, saved-scene edits or production overrides.
    [InitializeOnLoad]
    public static partial class MotionRepairRuntimeChecks
    {
        private const string SessionKey = "PB.MotionRepair.Run";
        private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static PolarityArenaSession session;
        private static LivingTrafficAgent[] actors;
        private static Camera observationCamera;
        private static Camera gameCamera;
        private static StreamWriter telemetry;
        private static StreamWriter events;
        private static string output;
        private static string mode;
        private static string observationFocusId;
        private static float startedAt, lastSample = -1f, nextFrame;
        private static double watchdog, nextHeartbeat;
        private static StreamWriter threatTelemetry;
        private static int frame, phase = -1;
        private static MotionRepairReactionPoseOrderObservation poseOrder;
        private static MotionRepairCallbackCollector callbackCollector;
        private static bool initialized;
        private static Vector3[] spawnPositions;
        private static Quaternion[] spawnRotations;
        private static double pauseUntil;
        private static bool pausedOnce, restartedOnce, capturePrepared;
        private static LivingTrafficAgent captureTarget;
        private static MotionRepairIndependentScenarios independent;
        private static LivingTrafficAgent[] savedActors;
        private static string[] independentNames;
        private static int independentIndex;
        private static MotionRepairSoleTelemetry soleTelemetry;
        private static Collider observationFloor;
        private static PlatformRuntimeController[] platformInputs;
        private static bool recordAspects;
        private static bool lightProfileObservations;
        // This gates only expensive Editor observations, never Runtime work.
        private static bool LightProfileObservationActive => lightProfileObservations &&
            independent != null && callbackCollector != null && MotionRepairCallbackProbe.Enabled;
        private static void RecordProfileObservationPolicy()
        {
            var suppressed = LightProfileObservationActive;
            if (suppressed && Time.captureFramerate != 0)
                throw new InvalidOperationException("094 profiling requires Time.captureFramerate=0; gallery clock is a separate run.");
            events.WriteLine("PROFILE_OBSERVATIONS scenario=" + (independent != null ? independent.Scenario : mode) +
                " callbackEnabled=" + MotionRepairCallbackProbe.Enabled + " lightRequested=" + lightProfileObservations +
                " cameraAndSoleSuppressed=" + suppressed + " fixedTime=" + F(Time.fixedTime) +
                " captureFramerate=" + Time.captureFramerate +
                " scope=actual-method-profile;not-total-Player-or-frame");
        }
        private static string[] aspectCases;
        private static MotionRepairProductionObstacleObservations obstacleObservations;
        private static MotionRepairManeuverObservations maneuverObservations;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static MotionRepairRuntimeChecks()
        {
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(SessionKey, false))
                {
                    callbackCollector?.Dispose();callbackCollector=null;
                    Application.runInBackground=SessionState.GetBool(SessionKey+".originalBackground",false);
                    SessionState.SetBool(SessionKey, false);
                    EditorApplication.Exit(0);
                }
            };
        }

        public static void Run()
        {
            var root = Environment.GetEnvironmentVariable("PB_MOTION_OUTPUT");
            if (string.IsNullOrWhiteSpace(root)) throw new InvalidOperationException("PB_MOTION_OUTPUT required");
            Directory.CreateDirectory(root);
            SessionState.SetBool(SessionKey, true);
            SessionState.SetBool(SessionKey+".originalBackground",Application.runInBackground);
            EditorApplication.isPaused=false;
            Application.runInBackground=true;
            SetGameViewport(1440, 900);
            EditorSceneManager.OpenScene(RequestedMotionScene, OpenSceneMode.Single);
            EditorApplication.isPlaying = true;
        }

        private static void SetGameViewport(int width, int height)
        {
            var editorAssembly=typeof(UnityEditor.Editor).Assembly;
            var viewType=editorAssembly.GetType("UnityEditor.GameView");
            var sizesType=editorAssembly.GetType("UnityEditor.GameViewSizes");
            var singleton=typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
            var sizes=singleton.GetProperty("instance").GetValue(null);
            var groupType=editorAssembly.GetType("UnityEditor.GameViewSizeGroupType");
            var group=sizesType.GetProperty("currentGroup",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)?.GetValue(sizes) ?? sizesType.GetMethod("GetGroup").Invoke(sizes,new[]{Enum.ToObject(groupType,0)});
            var sizeType=editorAssembly.GetType("UnityEditor.GameViewSize");
            var sizeKind=editorAssembly.GetType("UnityEditor.GameViewSizeType");
            var size=Activator.CreateInstance(sizeType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,
                new object[]{Enum.ToObject(sizeKind,1),width,height,"Motion repair Editor QA"},Inv);
            group.GetType().GetMethod("AddCustomSize").Invoke(group,new[]{size});
            var count=(int)group.GetType().GetMethod("GetTotalCount").Invoke(group,null);
            var view=EditorWindow.GetWindow(viewType, false, null, false);
            viewType.GetProperty("selectedSizeIndex",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).SetValue(view,count-1);
        }

        private static void Initialize()
        {
            output = Environment.GetEnvironmentVariable("PB_MOTION_OUTPUT");
            mode = Environment.GetEnvironmentVariable("PB_MOTION_MODE") ?? "production";
            if (mode.StartsWith("qa:", StringComparison.Ordinal))
            {
                var requestedCases = mode.Substring(3).Split(',');
                if (requestedCases.Length > 1 && requestedCases.Any(name =>
                    name.StartsWith("production-", StringComparison.Ordinal) || name.StartsWith("capture-", StringComparison.Ordinal)))
                    throw new InvalidOperationException("Production/capture diagnostic cases require a fresh saved scene per run; do not batch them after a captured or moved source body.");
            }
            observationFocusId = Environment.GetEnvironmentVariable("PB_MOTION_FOCUS_ID");
            recordAspects=Environment.GetEnvironmentVariable("PB_MOTION_ASPECTS")=="1";
            lightProfileObservations=Environment.GetEnvironmentVariable("PB_MOTION_LIGHT_PROFILE")=="1";
            aspectCases=Environment.GetEnvironmentVariable("PB_MOTION_ASPECT_CASES")?.Split(',');
            if(int.TryParse(Environment.GetEnvironmentVariable("PB_MOTION_CAPTURE_FPS"),out var captureFps))
            {
                if(captureFps<10 || captureFps>60)throw new ArgumentOutOfRangeException("PB_MOTION_CAPTURE_FPS");
                Time.captureFramerate=captureFps;
            }
            if(float.TryParse(Environment.GetEnvironmentVariable("PB_MOTION_FIXED_DT"),NumberStyles.Float,Inv,out var inputDt))
                Time.fixedDeltaTime=inputDt;
            session = Object.FindFirstObjectByType<PolarityArenaSession>();
            gameCamera = Object.FindFirstObjectByType<ArenaFollowCamera>()?.GameplayCamera;
            if (session == null || Time.frameCount < 6) return;
            if (!EnsureCityFrontendStart()) return;
            actors = session.LivingTrafficCoordinator?.Agents.ToArray() ?? Array.Empty<LivingTrafficAgent>();
            savedActors=actors;
            Directory.CreateDirectory(Path.Combine(output, "frames"));
            Directory.CreateDirectory(Path.Combine(output, "game"));
            if (CityProgress) Directory.CreateDirectory(Path.Combine(output, "game-ui"));
            if(recordAspects)foreach(var size in new[]{"1440x900","1024x1366","390x844"})Directory.CreateDirectory(Path.Combine(output,size));
            telemetry = new StreamWriter(Path.Combine(output, "telemetry.csv"));
            telemetry.WriteLine("time,phase,order,id,role,generation,state,eligible,x,y,z,vx,vy,vz,fx,fy,fz,yawRate,upDot,command,blocked,recovery,gaitPhase,gaitWeight,lfx,lfy,lfz,rfx,rfy,rfz,ltx,lty,ltz,rtx,rty,rtz,score,reactionState,standingBlocked,reactionSupport,temporaryShape,captureConstraintBlocked,constraints,visibleOpening,captureDiameter,boost,motorForwardX,motorForwardY,motorForwardZ,commandX,commandY,commandZ,personReorienting,personTurnTargetX,personTurnTargetY,personTurnTargetZ,personTurnSide");
            events = new StreamWriter(Path.Combine(output, "events.txt")) { AutoFlush = true };
            session.ScoreCommitted += ObserveProgressScore;
            foreach (var observedBody in session.CollectibleBodies)
                observedBody.LocomotionOwnershipRevoked += next =>
                {
                    var velocity = observedBody.Body.linearVelocity;
                    ObserveProgressRim(observedBody, next, velocity);
                    events?.WriteLine("CITY_PHYSICAL_LIFECYCLE time=" + F(Time.time-startedAt) +
                        " fixed=" + F(Time.fixedTime) + " id=" + observedBody.StableInstanceId +
                        " generation=" + observedBody.Generation + " state=" + next +
                        " bodyState=" + observedBody.State + " position=" + V(observedBody.Body.position) +
                        " velocity=" + V(velocity) + " boundsMinY=" + F(observedBody.WorldBounds.min.y) +
                        " boundsMaxY=" + F(observedBody.WorldBounds.max.y));
                };
            platformInputs=Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None);
            foreach(var platform in platformInputs)
                platform.Changed+=snapshot=>events?.WriteLine("PLATFORM_EVENT time="+F(Time.time-startedAt)+" realtime="+F(Time.realtimeSinceStartup)+" reasons="+snapshot.SuspendReasons);
            threatTelemetry=new StreamWriter(Path.Combine(output,"threats.csv")){AutoFlush=true};
            threatTelemetry.WriteLine("time,index,x,y,z,vx,vy,vz,radius");
            Application.logMessageReceived += OnLog;
            var scenePath = Path.Combine(Path.GetDirectoryName(Application.dataPath), SceneManager.GetActiveScene().path);
            var digest = BitConverter.ToString(SHA256.Create().ComputeHash(File.ReadAllBytes(scenePath))).Replace("-", "").ToLowerInvariant();
            File.WriteAllText(Path.Combine(output, "manifest.txt"), "scope=UNITY_EDITOR_PLAY_MODE\nmode="+mode+"\nscene_sha256="+digest+"\nutc="+DateTime.UtcNow.ToString("O")+"\nactive_build_target="+EditorUserBuildSettings.activeBuildTarget+"\nsource_revision="+(Environment.GetEnvironmentVariable("PB_MOTION_REVISION")??"working-tree")+"\n");
            File.AppendAllText(Path.Combine(output,"manifest.txt"),"fixed_dt="+F(Time.fixedDeltaTime)+"\neditor_focus_input=original OnApplicationFocus(true) only when ApplicationUnfocused observed; ordinary Pause/Home unchanged\ncontinuous_aspect_cameras="+recordAspects+"\n");
            File.AppendAllText(Path.Combine(output,"manifest.txt"),"aspect_cases="+(aspectCases!=null?string.Join(",",aspectCases):"ALL")+"\nwatchdog=900 wall seconds per scenario, reset only after completed scenario disposal\n");
            File.AppendAllText(Path.Combine(output,"manifest.txt"),"capture_clock_fps="+Time.captureFramerate+" (0=wall clock; nonzero=explicit simulated frame step for visual capture, excluded from performance evidence)\n");
            File.AppendAllText(Path.Combine(output,"manifest.txt"),"actual_scene="+SceneManager.GetActiveScene().path+"\ncity_smoke="+CitySmoke+"\npublic_frontend_input=one BeginStartRequest;not-UI-proof\n");
            if (Environment.GetEnvironmentVariable("PB_MOTION_CITY_SHORT") == "1")
                File.AppendAllText(Path.Combine(output,"manifest.txt"),"city_short=25-second development smoke, not a continuity PASS; obstacle observer records its labelled legacy minimum queries, not production course certification\n");
            if (Environment.GetEnvironmentVariable("PB_ADMISSION_DIAGNOSTIC") == "1")
                File.AppendAllText(Path.Combine(output,"manifest.txt"),"admission_diagnostic=passive snapshot at 20 seconds; City smoke capped at 25 seconds; not a continuity PASS\n");
            foreach(var a in actors) events.WriteLine("BODY "+a.StableInstanceId+" constraints="+a.Body.constraints+" inertia="+a.Body.inertiaTensor+" mass="+a.Body.mass+" damping="+a.Body.angularDamping);
            foreach(var a in actors) a.gameObject.AddComponent<MotionRepairContactRecorder>().Configure(events);
            events.WriteLine("START actors="+actors.Length+" mode="+mode+" viewport="+Screen.width+"x"+Screen.height);
            session.ScoreCommitted += (body,value) => events.WriteLine("SCORE time="+F(Time.time-startedAt)+" id="+body.StableInstanceId+" generation="+body.Generation+" value="+value+" total="+session.ScoreHalfUnits);
            if (!CitySmoke)
            {
                if (FrontendFlowController.Active != null) FrontendFlowController.Active.BeginStartRequest();
                session.RestartSession();
            }
            session.SetMoveIntentOverride(Vector2.zero);
            if(mode=="production" && Environment.GetEnvironmentVariable("PB_MOTION_OBSTACLES")=="1")
                obstacleObservations=new MotionRepairProductionObstacleObservations(Path.Combine(output,"obstacles.csv"),session,actors);
            var cameraObject = new GameObject("MotionRepairObservationCamera_EDITOR_ONLY");
            observationCamera = cameraObject.AddComponent<Camera>();
            observationCamera.CopyFrom(gameCamera);
            observationCamera.enabled = false;
            observationCamera.orthographic = false;
            observationCamera.fieldOfView = 40f;
            observationCamera.nearClipPlane = 0.05f;
            observationCamera.farClipPlane = 500f;
            startedAt = Time.time;
            watchdog = EditorApplication.timeSinceStartup;
            spawnPositions = actors.Select(a => a.Body.position).ToArray();
            spawnRotations = actors.Select(a => a.Body.rotation).ToArray();
            if (mode == "motor") PrepareMotorScene();
            if (mode.StartsWith("qa:", StringComparison.Ordinal))
            {
                independentNames=mode.Substring(3).Split(',');
                independent=MotionRepairIndependentScenarios.Install(session,savedActors,Path.Combine(output,independentNames[0]),independentNames[0]);
                if(Environment.GetEnvironmentVariable("PB_MOTION_POSE_ORDER")=="1")poseOrder=new MotionRepairReactionPoseOrderObservation(Path.Combine(output,independentNames[0],"pose-order.csv"),independent.ObservedActors);
                actors=independent.ObservedActors;
                if(independent.ObservationFloor != null)
                {
                    observationFloor=independent.ObservationFloor;
                    soleTelemetry=new MotionRepairSoleTelemetry(Path.Combine(output,independentNames[0],"sole-telemetry.csv"),actors);
                }
                startedAt=Time.time;
            }
            if(Environment.GetEnvironmentVariable("PB_MOTION_CALLBACK_PROFILE")=="1")
            {
                callbackCollector=new MotionRepairCallbackCollector(output);
                callbackCollector.SetContext(0,independent!=null?independentNames[0]:mode,actors.Length);
                RecordProfileObservationPolicy();
            }
            if (observationFocusId != null && !actors.Any(a => a.StableInstanceId == observationFocusId))
                throw new InvalidOperationException("PB_MOTION_FOCUS_ID did not match an observed actor: " + observationFocusId);
            File.AppendAllText(Path.Combine(output,"manifest.txt"), "observation_focus_id=" +
                (observationFocusId ?? "automatic") + "\nobservation_focus_scope=observation-camera-only\n");
            maneuverObservations=new MotionRepairManeuverObservations(Path.Combine(output,"maneuvers.csv"));
            initialized = true;
        }

        private static void PrepareMotorScene()
        {
            session.Pause();
            foreach(var platform in Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None))
                platform.Bind(null);
            // Clone the untouched saved roster BEFORE hiding the source bodies. Only the
            // input commands below are artificial; the actual rigidbodies/motor/rig run.
            var sourceRoots=session.gameObject.scene.GetRootGameObjects();
            var copies = new LivingTrafficAgent[actors.Length];
            for (int i = 0; i < actors.Length; i++)
            {
                var clone = Object.Instantiate(actors[i].gameObject);
                clone.name += "_ISOLATED_EDITOR_CHECK";
                copies[i] = clone.GetComponent<LivingTrafficAgent>();
            }
            foreach (var body in session.CollectibleBodies) body.gameObject.SetActive(false);
            session.enabled = false;
            foreach(var root in sourceRoots)
                if(!root.name.StartsWith("MotionRepair",StringComparison.Ordinal)) root.SetActive(false);
            actors = copies;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "MotionRepairTestFloor_EDITOR_ONLY";
            observationFloor=floor.GetComponent<Collider>();
            floor.transform.position = new Vector3(1000f, -0.1f, 1000f);
            floor.transform.localScale = new Vector3(6000f, 0.2f, 6000f);
            floor.GetComponent<Collider>().sharedMaterial = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>("Assets/PolarityBrawl/Settings/Physics/PB_PHYS_Collectible.asset");
            var grid = new Texture2D(64,64,TextureFormat.RGB24,false) { wrapMode=TextureWrapMode.Repeat, filterMode=FilterMode.Bilinear };
            for(int gy=0;gy<64;gy++)for(int gx=0;gx<64;gx++)
                grid.SetPixel(gx,gy,gx<2||gy<2 ? new Color(.4f,.5f,.53f) : new Color(.65f,.76f,.79f));
            grid.Apply();
            var floorMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color=Color.white };
            floorMaterial.mainTexture=grid;floorMaterial.mainTextureScale=new Vector2(6000,6000);
            floor.GetComponent<Renderer>().sharedMaterial=floorMaterial;
            for (int i = 0; i < actors.Length; i++)
            {
                var a=actors[i];
                var localForward=a.MotionRig.WorldPlanarForward(Quaternion.identity);
                var rotation=Quaternion.AngleAxis(Vector3.SignedAngle(localForward,Vector3.forward,Vector3.up),Vector3.up);
                var box=a.GetComponent<BoxCollider>();
                var y=box.size.y*Mathf.Abs(box.transform.lossyScale.y)*.5f-box.center.y*box.transform.lossyScale.y+.005f;
                // Separate the 40 s commanded courses even at the 5.2 m/s speed cap.
                // The old 16x25 m grid let different wheelbases collide during turns.
                var position=new Vector3(-1500+(i%11)*500f,y,-250+(i/11)*500f);
                a.Body.position=position; a.Body.rotation=rotation;
                a.Body.linearVelocity=Vector3.zero; a.Body.angularVelocity=Vector3.zero;
                a.ResetRuntimeState(); Invoke(a,"PrepareForDecision",Time.fixedTime);
                a.GetComponent<MotionRepairContactRecorder>().Configure(events);
                spawnPositions[i]=position; spawnRotations[i]=rotation;
            }
            Physics.SyncTransforms();
            soleTelemetry=new MotionRepairSoleTelemetry(Path.Combine(output,"sole-telemetry.csv"),actors);
            Time.timeScale=1f;
            events.WriteLine("MOTOR_ISOLATION_LAYOUT spacing=500 floor=6000 sourceClones=true input=existing40secondmotorphases noCoordinator=true");
            var driver=new GameObject("MotionRepairMotorDriver_EDITOR_ONLY").AddComponent<MotionRepairMotorDriver>();
            driver.Actors=actors; driver.StartedAt=Time.fixedTime;
            startedAt=Time.time;
        }

        private static void Update()
        {
            if (!SessionState.GetBool(SessionKey,false)) return;
            if(events!=null && EditorApplication.timeSinceStartup>=nextHeartbeat)
            {
                nextHeartbeat=EditorApplication.timeSinceStartup+5;
                events.WriteLine("HEARTBEAT wall="+EditorApplication.timeSinceStartup.ToString(Inv)+" play="+EditorApplication.isPlaying+" paused="+EditorApplication.isPaused+" compiling="+EditorApplication.isCompiling+" scale="+F(Time.timeScale)+" elapsed="+F(Time.time-startedAt)+" presentation="+session?.PresentationState);
            }
            if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
            EditorApplication.QueuePlayerLoopUpdate();
            try
            {
                if (!initialized) { Initialize(); return; }
                // Explicit automated focus INPUT through the original platform callback.
                // Do not override timeScale, Pause, Home, audio or any other suspend reason.
                foreach(var platform in platformInputs)
                    if(platform!=null && platform.gameObject.activeInHierarchy &&
                        (platform.Current.SuspendReasons & PlatformSuspendReason.ApplicationUnfocused)!=0)
                    {
                        events.WriteLine("FOCUS_INPUT before="+platform.Current.SuspendReasons+" time="+F(Time.time-startedAt)+" realtime="+F(Time.realtimeSinceStartup));
                        Invoke(platform,"OnApplicationFocus",true);
                        events.WriteLine("FOCUS_INPUT after="+platform.Current.SuspendReasons+" time="+F(Time.time-startedAt));
                    }
                if (EditorApplication.timeSinceStartup-watchdog>(CityProgress ? 1800 : 900)) throw new Exception("Editor runtime watchdog exceeded");
                var elapsed=Time.time-startedAt;
                if (CitySmoke && mode == "production" && cityStartReached &&
                    (FrontendFlowController.Active == null || FrontendFlowController.Active.Route != FrontendRoute.Match ||
                     session.PresentationState != ArenaPresentationState.Playing))
                    throw new InvalidOperationException("Continuous City observation interrupted: route=" +
                        (FrontendFlowController.Active == null ? "missing" : FrontendFlowController.Active.Route.ToString()) +
                        " presentation=" + session.PresentationState + " elapsed=" + F(elapsed) + "; no continuity verdict.");
                if(EditorApplication.isPaused)throw new Exception("Unexpected Editor pause interrupted physical evidence");
                if (CityProgress) TickCityProgress(elapsed);
                else if (mode=="production")
                {
                    if(elapsed<45f && !EmptyTraffic)
                    {
                        var target=actors.First(a=>a.Role==LivingTrafficRole.Person);
                        var delta=target.Body.position-session.AperturePosition;
                        session.SetMoveIntentOverride(elapsed>4f && delta.sqrMagnitude>4f ? new Vector2(delta.x,delta.z).normalized : Vector2.zero);
                    }
                    if(CitySmoke && elapsed>=45f)
                    {
                        session.SetMoveIntentOverride(Vector2.zero);
                        if(!cityMoveReleased)
                        {
                            cityMoveReleased=true;
                            events.WriteLine("MOVE_INPUT time="+F(elapsed)+" phase=city-observe45-through-end intent=0,0 ordinary-input-release");
                        }
                    }
                    if(!CitySmoke && elapsed>=60f && !capturePrepared)
                    {
                        capturePrepared=true;
                        captureTarget=actors.First(a=>a.Role==LivingTrafficRole.Person && a.IsMotorEligible);
                        session.SetApertureDiameterForValidation(4f);
                        session.SetTurboRequestForValidation(true);
                        events.WriteLine("CAPTURE_SETUP time="+F(elapsed)+" id="+captureTarget.StableInstanceId+" diameter=4 turbo=true");
                    }
                    if(!CitySmoke && elapsed>=60f && elapsed<72f && captureTarget!=null)
                    {
                        var delta=captureTarget.Body.position-session.AperturePosition;
                        session.SetMoveIntentOverride(new Vector2(delta.x,delta.z).normalized);
                        session.SetTurboRequestForValidation(true);
                    }
                    if ((!CitySmoke || EmptyTraffic) && elapsed>=72 && !pausedOnce)
                    {
                        RecordCityWorldSnapshot("BEFORE_PUBLIC_PAUSE",elapsed,false);
                        pausedOnce=true; session.Pause(); pauseUntil=EditorApplication.timeSinceStartup+1.0;
                        RecordCityWorldSnapshot("AFTER_PUBLIC_PAUSE_NOT_UI",elapsed,false);
                        events.WriteLine("PAUSE time="+F(elapsed)); Capture("pause.png",gameCamera,1440,900);
                    }
                    if (pausedOnce && pauseUntil>0 && EditorApplication.timeSinceStartup>=pauseUntil)
                    {
                        RecordCityWorldSnapshot("BEFORE_PUBLIC_RESUME",elapsed,false);
                        session.Resume();pauseUntil=0;events.WriteLine("RESUME time="+F(elapsed));
                        RecordCityWorldSnapshot("AFTER_PUBLIC_RESUME_NOT_UI",elapsed,false);
                    }
                    if ((!CitySmoke || EmptyTraffic) && elapsed>=74 && !restartedOnce)
                    {
                        RecordCityWorldSnapshot("BEFORE_PUBLIC_RESTART",elapsed,false);
                        restartedOnce=true;session.RestartSession();events.WriteLine("RESTART time="+F(elapsed));
                        RecordCityWorldSnapshot("AFTER_PUBLIC_RESTART_NOT_UI",elapsed,false);
                        Capture("restart.png",gameCamera,1440,900);
                    }
                }
                if (EmptyTraffic) TickEmptyTraffic(elapsed);
                phase=mode=="motor" ? MotionRepairMotorDriver.PhaseFor(elapsed) : (elapsed<60?0:elapsed<72?1:elapsed<74?2:3);
                if (Time.fixedTime>lastSample+.045f)
                { Sample(elapsed);lastSample=Time.fixedTime; }
                if (elapsed>=nextFrame && !LightProfileObservationActive)
                {
                    nextFrame=elapsed+.1f;
                    var humans=actors.Where(a=>a.Role==LivingTrafficRole.Person && a.gameObject.activeInHierarchy).ToArray();
                    var target=observationFocusId != null
                        ? (actors.SingleOrDefault(a => a.StableInstanceId == observationFocusId) ??
                            throw new InvalidOperationException("Observation focus actor disappeared: " + observationFocusId))
                        : independent!=null ? independent.FocusAgent : mode=="motor" ? humans.FirstOrDefault() :
                        (elapsed<20?humans.FirstOrDefault():elapsed<40?actors.FirstOrDefault(a=>a.Role==LivingTrafficRole.Vehicle && a.gameObject.activeInHierarchy):humans.LastOrDefault());
                    if (target!=null)
                    {
                        var p=target.gameObject.activeInHierarchy ? target.Body.position : target.transform.position;
                        var isVehicle = target.Role == LivingTrafficRole.Vehicle;
                        var offset=isVehicle ? new Vector3(5f,14f,6f) : new Vector3(3.5f,2.3f,4f);
                        if (!isVehicle && Environment.GetEnvironmentVariable("PB_MOTION_OBSERVATION_OVERHEAD") == "1")
                            offset = new Vector3(2f,8f,3f);
                        observationCamera.orthographic = isVehicle && independent != null;
                        observationCamera.orthographicSize = 6.5f;
                        observationCamera.transform.position=p+offset;
                        observationCamera.transform.LookAt(p+Vector3.up*.6f);
                        Capture("frames/frame-"+frame.ToString("D5")+".jpg",observationCamera,960,600);
                        if(recordAspects && (aspectCases==null || aspectCases.Contains(independent!=null?independent.Scenario:mode)))
                        {
                            var pose=observationCamera.transform.position;
                            var ortho=observationCamera.orthographicSize;
                            foreach(var size in new[]{new Vector2Int(1440,900),new Vector2Int(1024,1366),new Vector2Int(390,844)})
                            {
                                var aspect=(float)size.x/size.y;
                                observationCamera.transform.position=p+offset*Mathf.Max(1f,.85f/aspect);
                                observationCamera.transform.LookAt(p+Vector3.up*.6f);
                                observationCamera.orthographicSize=ortho*Mathf.Max(1f,.85f/aspect);
                                Capture(size.x+"x"+size.y+"/frame-"+frame.ToString("D5")+".jpg",observationCamera,size.x,size.y);
                            }
                            observationCamera.transform.position=pose;
                            observationCamera.transform.LookAt(p+Vector3.up*.6f);
                            observationCamera.orthographicSize=ortho;
                        }
                    }
                    var denseGameFrames = CityProgress;
                    if ((denseGameFrames || frame%5==0) && (mode=="production" || independent!=null && independent.UsesProductionSession))
                        Capture("game/frame-"+(denseGameFrames ? frame : frame/5).ToString("D5")+".jpg",gameCamera,960,600);
                    if (CityProgress) ScreenCapture.CaptureScreenshot(Path.Combine(output,"game-ui/frame-"+frame.ToString("D5")+".png"));
                    events.WriteLine("FRAME "+frame+" time="+F(elapsed)+" phase="+phase+" target="+(target?.StableInstanceId??"none")+" realtime="+F(Time.realtimeSinceStartup));
                    if(!CityProgress && (mode=="production" || independent!=null && independent.UsesProductionSession) && (frame==20||frame==100||frame==300||frame==600))
                        ScreenCapture.CaptureScreenshot(Path.Combine(output,"editor-gameview-"+frame+".png"));
                    CaptureGallery(elapsed);
                    frame++;
                }
                var end=EmptyTraffic ? 80f : CityProgress ? (progressCompletedAt >= 0f ? progressCompletedAt + 5f : 900f) : mode=="motor"?40f:CitySmoke?145f:78f;
                var cityDuration = Environment.GetEnvironmentVariable("PB_MOTION_CITY_DURATION");
                if (CitySmoke && !CityProgress && !string.IsNullOrEmpty(cityDuration))
                {
                    if (!float.TryParse(cityDuration, NumberStyles.Float, Inv, out end) ||
                        !float.IsFinite(end) || end < 145f || end > 300f)
                        throw new ArgumentOutOfRangeException("PB_MOTION_CITY_DURATION", "Extended observation must be 145..300 seconds.");
                }
                if (CitySmoke && !CityProgress && (Environment.GetEnvironmentVariable("PB_ADMISSION_DIAGNOSTIC") == "1" ||
                    Environment.GetEnvironmentVariable("PB_MOTION_CITY_SHORT") == "1")) end = 25f;
                if(independent!=null)
                {
                    if(independent.Complete)
                    {
                        if(independent.Failure!=null)throw new Exception(independent.Failure);
                        if(++independentIndex<independentNames.Length)
                        {
                            poseOrder?.Dispose();poseOrder=null;
                            independent.DisposeFixture();
                            var name=independentNames[independentIndex];
                            independent=MotionRepairIndependentScenarios.Install(session,savedActors,Path.Combine(output,name),name);
                            watchdog=EditorApplication.timeSinceStartup;
                            if(Environment.GetEnvironmentVariable("PB_MOTION_POSE_ORDER")=="1")poseOrder=new MotionRepairReactionPoseOrderObservation(Path.Combine(output,name,"pose-order.csv"),independent.ObservedActors);
                            actors=independent.ObservedActors;
                            callbackCollector?.SetContext(independentIndex,name,actors.Length);
                            if(callbackCollector!=null)RecordProfileObservationPolicy();
                            soleTelemetry?.Dispose();soleTelemetry=null;
                            if(independent.ObservationFloor != null)
                            {
                                observationFloor=independent.ObservationFloor;
                                soleTelemetry=new MotionRepairSoleTelemetry(Path.Combine(output,name,"sole-telemetry.csv"),actors);
                            }
                            events.WriteLine("SCENARIO "+name+" time="+F(elapsed));
                        }
                        else Finish();
                    }
                }
                else if (elapsed>=end) Finish();
            }
            catch(Exception ex)
            {
                if(events!=null)events.WriteLine("FATAL "+ex);
                Debug.LogException(ex);
                SessionState.SetBool(SessionKey,false);
                callbackCollector?.Dispose();callbackCollector=null;
                soleTelemetry?.Dispose();soleTelemetry=null;
                obstacleObservations?.Dispose();obstacleObservations=null;
            maneuverObservations?.Dispose();maneuverObservations=null;
                threatTelemetry?.Dispose();
                telemetry?.Dispose();events?.Dispose();Application.runInBackground=SessionState.GetBool(SessionKey+".originalBackground",false);EditorApplication.Exit(1);
            }
        }

        private static void Sample(float time)
        {
            RecordCityWorldSnapshot("LIFECYCLE_CHANGE",time,true);
            foreach(var a in actors)
            {
                var p=a.Body.position;var v=a.Body.linearVelocity;var forward=a.MotionRig.WorldPlanarForward(a.Body.rotation);
                var rig=a.MotionRig;
                var human=Get(rig,"humanoidBinding");
                var lf=BonePosition(human,"leftFoot");var rf=BonePosition(human,"rightFoot");
                var lt=BonePosition(human,"leftToe");var rt=BonePosition(human,"rightToe");
                // Anatomical visual front, independent of the motor's declared forward.
                if(human!=null)
                {
                    var anatomical=(lt-lf+rt-rf);anatomical.y=0;
                    if(anatomical.sqrMagnitude>1e-8f)forward=anatomical.normalized;
                }
                var command=(Vector3)(Get(a,"targetPlanarVelocity")??Vector3.zero);
                telemetry.WriteLine(string.Join(",",new[]{F(time),phase.ToString(),a.CoordinatorOrder.ToString(),a.StableInstanceId,a.Role.ToString(),a.CollectibleBody.Generation.ToString(),a.CollectibleBody.State.ToString(),a.IsMotorEligible?"1":"0",V(p),V(v),V(forward),F(a.Body.angularVelocity.y*Mathf.Rad2Deg),F(Vector3.Dot(a.Body.rotation*Vector3.up,Vector3.up)),F(command.magnitude),((bool)(Get(a,"obstacleBlocked")??false))?"1":"0",((float)(Get(a,"recoveryEndsAt")??float.NegativeInfinity)>Time.fixedTime)?"1":"0",F((float)rig.LibraryGaitPhase),F(rig.LibraryGaitWeight),V(lf),V(rf),V(lt),V(rt),session.ScoreHalfUnits.ToString(),a.PersonReaction?.State.ToString()??"NA",a.PersonReaction?.StandingBlocked.ToString()??"NA",a.PersonReaction?.HasGroundSupport.ToString()??"NA",a.CollectibleBody.HasTemporaryLocomotionShape.ToString(),a.PersonReaction?.CaptureConstraintBlocked.ToString()??"NA",((int)a.Body.constraints).ToString(),F(session.VisibleOpeningDiameter),F(session.CaptureDiameter),session.BoostActive.ToString(),V(a.MotionRig.WorldPlanarForward(a.Body.rotation)),V(command),((bool)(Get(a,"personReorienting")??false)).ToString(),V((Vector3)(Get(a,"personTurnTargetHeading")??Vector3.zero)),((int)(Get(a,"personTurnSide")??0)).ToString()}));
            }
            if(!LightProfileObservationActive)
                soleTelemetry?.Sample(independent!=null ? independent.Elapsed : time,phase,observationFloor.bounds.max.y);
            obstacleObservations?.Sample(time);
            var observedCoordinator=independent!=null && !independent.UsesProductionSession
                ? Get(independent,"coordinator") as LivingTrafficCoordinator
                : mode=="motor" ? null : session.LivingTrafficCoordinator;
            maneuverObservations?.Sample(independent!=null?independent.Elapsed:time,
                independent!=null?independent.Scenario:mode,observedCoordinator);
            if(mode=="production" && Get(session,"livingTrafficThreatScratch") is LivingTrafficThreatSnapshot[] observedThreats)
                for(int ti=0;ti<observedThreats.Length;ti++)
                {
                    var threat=observedThreats[ti];
                    if(threat.IsValid)threatTelemetry.WriteLine(F(time)+","+ti+","+V(threat.Position)+","+V(threat.Velocity)+","+F(threat.Radius));
                }
        }

        private static Vector3 BonePosition(object human,string name)
        { var t=Get(human,name) as Transform;return t!=null?t.position:Vector3.zero; }
        internal static object Get(object target,string field)
        { return target?.GetType().GetField(field,Private)?.GetValue(target); }
        internal static object Invoke(object target,string method,params object[] args)
        { return target.GetType().GetMethod(method,Private).Invoke(target,args); }
        private static string F(float value)=>value.ToString("0.#####",Inv);
        private static string V(Vector3 v)=>F(v.x)+","+F(v.y)+","+F(v.z);
        private static void OnLog(string message,string stack,LogType type)
        { if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)events?.WriteLine(type+" "+message+"\n"+stack); }
        private static void Capture(string file,Camera camera,int width,int height)
        {
            if(camera==null)return;
            var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            var old=camera.targetTexture;var active=RenderTexture.active;var oldAspect=camera.aspect;
            try
            {
                camera.targetTexture=target;camera.aspect=(float)width/height;camera.Render();RenderTexture.active=target;
                var pixels=new Texture2D(width,height,TextureFormat.RGB24,false);
                pixels.ReadPixels(new Rect(0,0,width,height),0,0);pixels.Apply();
                File.WriteAllBytes(Path.Combine(output,file),file.EndsWith(".jpg")?pixels.EncodeToJPG(85):pixels.EncodeToPNG());
                Object.DestroyImmediate(pixels);
            }
            finally {camera.targetTexture=old;camera.aspect=oldAspect;RenderTexture.active=active;RenderTexture.ReleaseTemporary(target);}
        }
        private static void Finish()
        {
            RecordCityWorldSnapshot("END",Time.time-startedAt,false);
            callbackCollector?.Dispose();callbackCollector=null;
            poseOrder?.Dispose();poseOrder=null;
            events.WriteLine("COMPLETED elapsed="+F(Time.time-startedAt)+" frames="+frame);
            Capture("desktop-1440x900.png",gameCamera,1440,900);
            Capture("tablet-editor-1024x1366.png",gameCamera,1024,1366);
            Capture("mobile-editor-390x844.png",gameCamera,390,844);
            soleTelemetry?.Dispose();soleTelemetry=null;
            obstacleObservations?.Dispose();obstacleObservations=null;
            maneuverObservations?.Dispose();maneuverObservations=null;
            telemetry.Flush();telemetry.Dispose();telemetry=null;
            threatTelemetry?.Dispose();threatTelemetry=null;
            Application.logMessageReceived-=OnLog;events.Dispose();events=null;
            EditorApplication.isPlaying=false;
        }
    }

    public sealed class MotionRepairContactRecorder : MonoBehaviour
    {
        private StreamWriter writer;
        private LivingTrafficAgent agent;
        public void Configure(StreamWriter output){writer=output;agent=GetComponent<LivingTrafficAgent>();}
        private void OnCollisionEnter(Collision collision)
        {
            if(writer==null||agent==null)return;
            try{writer.WriteLine("CONTACT fixed="+Time.fixedTime.ToString("R",CultureInfo.InvariantCulture)+" id="+agent.StableInstanceId+" other="+collision.gameObject.name+" impulse="+collision.impulse.ToString("R"));}catch(ObjectDisposedException){}
        }
    }

    public sealed class MotionRepairMotorDriver : MonoBehaviour
    {
        public LivingTrafficAgent[] Actors;
        public float StartedAt;
        public static int PhaseFor(float elapsed)=>elapsed<4?0:elapsed<12?1:elapsed<20?2:elapsed<28?3:elapsed<30?4:elapsed<34?5:elapsed<36?6:7;
        private bool impulse;
        private void FixedUpdate()
        {
            var t=Time.fixedTime-StartedAt;
            var phase=PhaseFor(t);
            foreach(var a in Actors)
            {
                MotionRepairRuntimeChecks.Invoke(a,"PrepareForDecision",Time.fixedTime);
                var angle=phase==1?90f:phase==2?-90f:phase==3?180f:0f;
                var heading=Quaternion.AngleAxis(angle,Vector3.up)*Vector3.forward;
                var speed=phase==4||phase==7?0f:phase==5?a.Profile.FleeSpeed:a.Profile.CruiseSpeed;
                MotionRepairRuntimeChecks.Invoke(a,"SetMotorDecision",heading,speed,Time.fixedDeltaTime);
                if(phase==6&&!impulse)a.Body.AddForce(Vector3.right*1.5f,ForceMode.VelocityChange);
                MotionRepairRuntimeChecks.Invoke(a,"ApplyMotor",Time.fixedDeltaTime,true);
            }
            if(phase==6)impulse=true;
        }
    }
}
