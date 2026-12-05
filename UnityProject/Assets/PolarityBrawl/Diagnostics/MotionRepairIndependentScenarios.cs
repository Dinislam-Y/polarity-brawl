#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Editor.DownloadedAssets
{
    // Independent QA instrumentation. Keep outside Assets until Development Lead integrates it.
    // Install only after the saved production session initializes. Development diagnostics are
    // not acceptance; formal deeper QA requires the independent smoke gate to pass first.
    // This driver never edits/saves the production scene or builds a Player.
    // Its CSV contains observations, not an automatic claim that a checklist item passed.
    public sealed partial class MotionRepairIndependentScenarios : MonoBehaviour
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public Collider ObservationFloor => floor != null ? floor.GetComponent<Collider>() : null;
        public LivingTrafficAgent[] ObservedActors { get; private set; }
        public LivingTrafficAgent FocusAgent => participants == null || participants.Length == 0 ? null : participants[0];
        public bool Complete { get; private set; }
        public bool UsesProductionSession => production;
        public string Scenario { get; private set; }
        public string Failure { get; private set; }
        public float Elapsed => Time.fixedTime - startedAt;
        public float Duration { get; private set; }
        public static readonly string[] Names = {
            "parallel", "separating", "following", "head-on", "crossing", "side-clear", "queue",
            "post-edge", "bus-corner", "left-only", "right-only", "recovery-clear", "recovery-rear-blocked",
            "boundary-edge", "boundary-corner", "opposed-threats", "threat-removed",
            "lifecycle-person", "lifecycle-native", "lifecycle-proxy", "disable-native", "disable-proxy", "disable-enable",
            "collision-prop", "allocation", "capture-person", "capture-person-swing", "capture-vehicle",
            "human-plus45", "human-minus45", "human-plus179-noise", "human-minus179-noise",
            "human-hold10", "human-backward-impulse", "pursuit-person"
        };
        private PolarityArenaSession session;
        private LivingTrafficCoordinator coordinator;
        private LivingTrafficAgent[] participants;
        private ConvexArenaBoundary boundary;
        private readonly LivingTrafficThreatSnapshot[] threats = new LivingTrafficThreatSnapshot[2];
        private readonly List<GameObject> ownedObjects = new List<GameObject>();
        private readonly Dictionary<string, int> captureRewards = new Dictionary<string, int>();
        private StreamWriter trace, events, wheels, threatTrace, tickProfile;
        private Vector3 pursuerPosition, pursuerVelocity;
        private GameObject pursuerMarker;
        private Material pursuerMaterial;
        private float startedAt;
        private int stage = -1, tick, threatCount;
        private bool production, directRecovery, directHuman, humanImpulseSent, lifecycle, expirySent, duplicateAttempted;
        private bool hadCapture;
        private bool IsWheelDisable => Scenario=="disable-native" || Scenario=="disable-proxy";
        private MotionRepairMenuPauseInputs menuInputs;
        private int originalGeneration;
        private long productionTickBytes;
        private int measuredTicks;
        private GameObject floor;
        private Vector3 origin = new Vector3(1000f, 0f, 1000f);
        private static readonly MethodInfo Prepare = typeof(LivingTrafficAgent).GetMethod("PrepareForDecision", Fields);
        private static readonly MethodInfo Decision = typeof(LivingTrafficAgent).GetMethod("SetMotorDecision", Fields);
        private static readonly MethodInfo Motor = typeof(LivingTrafficAgent).GetMethod("ApplyMotor", Fields);
        private static readonly MethodInfo RefreshReactionVisual = typeof(LivingTrafficAgent).GetMethod("RefreshPersonReactionVisuals", Fields);
        private static readonly MethodInfo Blocked = typeof(LivingTrafficAgent).GetMethod("SetBlockedByObstacle", Fields);

        internal static bool MatchesSavedRoster(PolarityArenaSession session, LivingTrafficAgent[] source)
        {
            if (session == null || source == null || session.LivingTrafficCoordinator == null ||
                !source.SequenceEqual(session.LivingTrafficCoordinator.Agents)) return false;
            var vehicles = source.Count(a => a != null && a.Role == LivingTrafficRole.Vehicle);
            var people = source.Count(a => a != null && a.Role == LivingTrafficRole.Person);
            return (source.Length == 66 && vehicles == 57 && people == 9 ||
                    source.Length == 93 && vehicles == 75 && people == 18) &&
                source.Select(a => a.StableInstanceId).Distinct().Count() == source.Length;
        }

        public static MotionRepairIndependentScenarios Install(PolarityArenaSession session,
            LivingTrafficAgent[] savedActors, string outputDirectory, string scenarioName)
        {
            if (!Application.isPlaying || !MatchesSavedRoster(session, savedActors))
                throw new InvalidOperationException("Independent scenarios require the exact initialized saved 57/9 or 75/18 production roster.");
            if (!Names.Contains(scenarioName) && !ContactScenarioNames.Contains(scenarioName) && !AdditionalHumanNames.Contains(scenarioName) && !RemainingInputNames.Contains(scenarioName)) throw new ArgumentOutOfRangeException(nameof(scenarioName));
            var host = new GameObject("IndependentMotionQA_EDITOR_ONLY");
            var driver = host.AddComponent<MotionRepairIndependentScenarios>();
            driver.session = session;
            driver.Scenario = scenarioName;
            Directory.CreateDirectory(outputDirectory);
            driver.tickProfile = new StreamWriter(Path.Combine(outputDirectory,"tick-profile.csv"));
            driver.tickProfile.WriteLine("time,tick,activeReactions,actorCount,elapsedMicroseconds,managedBytes,gcAllocEvents,nativeFailureCount,nativeFailureCapacity");
            driver.trace = new StreamWriter(Path.Combine(outputDirectory, "independent-" + scenarioName + ".csv"));
            driver.wheels = new StreamWriter(Path.Combine(outputDirectory, "independent-" + scenarioName + "-wheels.csv"));
            driver.wheels.WriteLine("time,tick,id,rigKind,wheel,radius,steerable,rollDirection,rollDegrees,steerDegrees,qx,qy,qz,qw,px,py,pz,cx,cy,cz");
            driver.events = new StreamWriter(Path.Combine(outputDirectory, "independent-" + scenarioName + "-events.txt")) { AutoFlush = true };
            driver.trace.WriteLine("time,tick,scenario,stage,order,id,role,generation,state,eligible,x,y,z,vx,vy,vz,fx,fz,yawRate,upDot,commandX,commandZ,blocked,recovery,stuckSeconds,recoveryEnds,cooldown,pairScale,bypassSide,phase,weight,constraints,kinematic,footLx,footLy,footLz,toeLx,toeLy,toeLz,footRx,footRy,footRz,toeRx,toeRy,toeRz,score");
            driver.production = scenarioName.StartsWith("capture-", StringComparison.Ordinal) ||
                scenarioName.StartsWith("production-reaction-", StringComparison.Ordinal) || scenarioName == "production-pause-reverse" || scenarioName.StartsWith("production-world-",StringComparison.Ordinal);
            driver.Duration = scenarioName == "pursuit-person" ? 24f : scenarioName == "human-hold10" ? 14f : scenarioName.StartsWith("human-",StringComparison.Ordinal) ? 8f : scenarioName == "allocation" ? 22f : driver.production ? 16f : scenarioName=="left-only" || scenarioName=="right-only" ? 36f : scenarioName.StartsWith("lifecycle", StringComparison.Ordinal) ? 7f : 12f;
            if (scenarioName == "pursuit-person")
            {
                driver.threatTrace = new StreamWriter(Path.Combine(outputDirectory,"independent-pursuit-person-threats.csv"));
                driver.threatTrace.WriteLine("time,tick,actorId,actorX,actorY,actorZ,beforeX,beforeY,beforeZ,x,y,z,vx,vy,vz,radius,stopDistance,requestedSpeed,distanceBefore,distanceAtCoordinatorInput,moving");
            }
            driver.events.WriteLine("SCOPE=" + (driver.production ? "P: unmodified production session; validation input only" : "I: cloned saved " + savedActors.Length + "-roster; real Rigidbody/motor/coordinator; inactive nonparticipants"));
            driver.events.WriteLine("SCENARIO=" + scenarioName + " FIXED_DT=" + F(Time.fixedDeltaTime));
            driver.events.WriteLine("OBSERVATIONS_ONLY: raw values require independent interpretation and visual review. No overall QA pass is emitted.");
            try
            {
                if(driver.IsProductionWorldContact)driver.PrepareProductionWorldContact(savedActors);
                else if (driver.IsProductionReaction) driver.PrepareProductionReaction(savedActors);
                else if (scenarioName == "production-pause-reverse") driver.PrepareProductionMenuOnly(savedActors);
                else if (driver.production) driver.PrepareCapture(savedActors);
                else driver.PrepareIsolated(savedActors);
                driver.startedAt = Time.fixedTime;
                driver.InitializeLocalPoseObservations(outputDirectory);
                foreach (var a in driver.participants)
                    driver.events.WriteLine("FIXTURE " + a.StableInstanceId + " position=" + a.Body.position.ToString("R") + " rotation=" + a.Body.rotation.ToString("R") + " mass=" + F(a.Body.mass) + " inertia=" + a.Body.inertiaTensor.ToString("R") + " boxSize=" + a.GetComponent<BoxCollider>().size.ToString("R") + " boxCenter=" + a.GetComponent<BoxCollider>().center.ToString("R"));
            }
            catch (Exception ex) { driver.Fail(ex); throw; }
            return driver;
        }

        private void PrepareIsolated(LivingTrafficAgent[] source)
        {
            session.Pause();
            // The production session is deliberately paused in this isolated fixture.
            // Disconnect its external focus callbacks so they cannot later overwrite
            // the fixture clock. Production-mode runs keep these bindings untouched.
            foreach(var platform in Object.FindObjectsByType<PlatformRuntimeController>(FindObjectsSortMode.None))
                platform.Bind(null);
            var sourceRoots=session.gameObject.scene.GetRootGameObjects();
            ObservedActors = new LivingTrafficAgent[source.Length];
            // Clone before deactivating originals; cloned meshes/materials/rig/body remain the saved candidate's.
            for (int i = 0; i < source.Length; i++)
            {
                var clone = Object.Instantiate(source[i].gameObject);
                clone.name += "_INDEPENDENT_QA_CLONE";
                ownedObjects.Add(clone);
                ObservedActors[i] = clone.GetComponent<LivingTrafficAgent>();
                // The production camera may have culled this original before it was
                // cloned. Isolated evidence uses its own camera and no production
                // visibility updater; clear only that transient culling flag.
                foreach (var renderer in clone.GetComponentsInChildren<Renderer>(true))
                    renderer.forceRenderingOff = false;
                clone.SetActive(false);
                var scaleInput=Environment.GetEnvironmentVariable("PB_MOTION_PERSON_SCALE");
                if(!string.IsNullOrEmpty(scaleInput) && ObservedActors[i].Role==LivingTrafficRole.Person)
                {
                    if(Scenario!="car-person-walking" || !float.TryParse(scaleInput,NumberStyles.Float,Inv,out var factor) || factor<.5f || factor>1.5f)
                        throw new InvalidOperationException("Person scale calibration is an explicit car-person-walking isolated input only.");
                    var rig=ObservedActors[i].MotionRig;
                    Call(rig,"ResetVisualPose");
                    clone.transform.localScale*=factor;
                    // The explicit initial scale is also the clone's reset baseline;
                    // otherwise Place.ResetToSpawn silently restores the source scale.
                    Set(ObservedActors[i].CollectibleBody,"authoredLocalScale",clone.transform.localScale);
                    rig.ConfigurePerson(rig.VisualsRoot,(Vector3)Get(rig,"wrapperLocalForward"),
                        (LivingTrafficHumanoidBinding)Get(rig,"humanoidBinding"),
                        (float)Get(rig,"groundSupportCorrectionMetres")*factor);
                    Event("ISOLATED_PERSON_SCALE_INPUT id="+ObservedActors[i].StableInstanceId+" factor="+F(factor)+
                        "; initial clone scale and authored pose calibration only; source production scene unchanged");
                }
            }
            foreach (var b in session.CollectibleBodies) b.gameObject.SetActive(false);
            session.enabled = false;
            foreach(var root in sourceRoots)
                if(!root.name.StartsWith("MotionRepair",StringComparison.Ordinal) && root!=gameObject &&
                   !root.name.StartsWith("IndependentMotionQA",StringComparison.Ordinal)) root.SetActive(false);
            floor = Cube("QA_FLOOR", origin + Vector3.down * .1f, new Vector3(170f, .2f, 170f));
            AddFixtureSurfaceEvidence();
            floor.GetComponent<Collider>().sharedMaterial = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>("Assets/PolarityBrawl/Settings/Physics/PB_PHYS_Collectible.asset");
            boundary = new ConvexArenaBoundary(new[] {
                new Float2(920,920), new Float2(1080,920), new Float2(1080,1080), new Float2(920,1080)
            });
            var vehicleIndices = ObservedActors.Select((a,i) => (a,i)).Where(x => x.a.Role == LivingTrafficRole.Vehicle).Select(x => x.i).ToArray();
            var person = ObservedActors.First(a => a.Role == LivingTrafficRole.Person);
            var cars = vehicleIndices.Select(i => ObservedActors[i]).OrderBy(a => LongHalf(a)).ToArray();
            var small = cars[0];
            var second = cars[1];
            var bus = cars.Last();
            participants = new[] { small };
            var gap = SideHalf(small) + SideHalf(second) + .35f;
            var frontGap = LongHalf(small) + LongHalf(second) + .4f;
            if (new[] {"parallel","separating","following","head-on","crossing","side-clear"}.Contains(Scenario))
                participants = new[] { small, second };
            if (Scenario == "queue") participants = cars.Take(5).ToArray();
            if (Scenario == "allocation") participants = ObservedActors;
            if (Scenario.StartsWith("human-",StringComparison.Ordinal))
            {
                participants=ObservedActors.Where(a=>a.Role==LivingTrafficRole.Person).ToArray();
                directHuman=true;
            }
            if (Scenario == "bus-corner" || Scenario == "left-only" || Scenario == "right-only") participants = new[] { bus };
            if (Scenario == "boundary-edge" || Scenario == "boundary-corner") participants = new[] { bus, person };
            if (Scenario == "lifecycle-person" || Scenario == "pursuit-person") participants = new[] { person };
            if ((Scenario == "lifecycle-native" || Scenario == "disable-native")) participants = new[] { ObservedActors.First(a => a.Role == LivingTrafficRole.Vehicle && a.MotionRig.Kind == LivingTrafficMotionRigKind.VehicleNativeWheels) };
            if ((Scenario == "lifecycle-proxy" || Scenario == "disable-proxy")) participants = new[] { ObservedActors.First(a => a.Role == LivingTrafficRole.Vehicle && a.MotionRig.Kind == LivingTrafficMotionRigKind.VehicleProxyWheels) };
            foreach (var a in participants) Place(a, Vector3.zero, 0f);
            if(directHuman)
                for(int i=0;i<participants.Length;i++) Place(participants[i],(participants.Length > 9 ? new Vector3(-40+(i%5)*20,0,-30+(i/5)*20) : new Vector3(-24+(i%3)*24,0,-24+(i/3)*24)),0);
            switch (Scenario)
            {
                case "pursuit-person":
                    // Start just outside the stop radius so the ordinary sampled pursuit controller
                    // is moving. The actor is never repositioned again after this fixture setup.
                    Place(person,new Vector3(2.2f,0,0),90f);
                    pursuerPosition=origin;
                    threatCount=1;
                    threats[0]=new LivingTrafficThreatSnapshot(pursuerPosition,Vector3.zero,.75f);
                    pursuerMarker=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    pursuerMarker.name="QA_SYNTHETIC_PURSUER_radius_075";
                    ownedObjects.Add(pursuerMarker);
                    Object.DestroyImmediate(pursuerMarker.GetComponent<Collider>());
                    pursuerMarker.transform.position=pursuerPosition+Vector3.up*.012f;
                    pursuerMarker.transform.localScale=new Vector3(1.5f,.01f,1.5f);
                    pursuerMaterial=pursuerMarker.GetComponent<Renderer>().material;
                    pursuerMaterial.color=Color.black;
                    Event("PURSUIT_INPUT speed=6.5 stopDistance=2 radius=0.75 initialDistance=2.2 actor=realRigidbody coordinator=real; marker has no collider and does not capture");
                    break;
                case "parallel": Place(second,new Vector3(gap,0,0),0); break;
                case "separating": Place(small,new Vector3(-gap*.5f,0,0),-30); Place(second,new Vector3(gap*.5f,0,0),30); break;
                case "following": Place(second,new Vector3(0,0,frontGap+1),0); second.Body.linearVelocity=Vector3.forward*1.2f; small.Body.linearVelocity=Vector3.forward*3.6f; break;
                case "head-on": Place(small,new Vector3(0,0,-frontGap-2),0); Place(second,new Vector3(0,0,frontGap+2),180); break;
                case "crossing": Place(small,new Vector3(-6,0,0),90); Place(second,new Vector3(0,0,-6),0); break;
                case "side-clear": Place(second,new Vector3(gap,0,-1),90); break;
                case "queue":
                    var back=0f;
                    for(int i=0;i<participants.Length;i++) { var a=participants[i]; Place(a,new Vector3(0,0,-back),0); back+=LongHalf(a)*2f+1f; }
                    break;
                case "allocation":
                    for(int i=0;i<participants.Length;i++) Place(participants[i],new Vector3(-60+(i%11)*12,0,-30+(i/11)*12),0);
                    break;
                case "post-edge": Cube("QA_EDGE_POST",origin+new Vector3(SideHalf(small)-.04f,1f,5f),new Vector3(.12f,2f,.12f)); break;
                case "bus-corner": Cube("QA_BUS_CORNER",origin+new Vector3(SideHalf(bus)+.3f,1f,LongHalf(bus)+3f),new Vector3(2.4f,2f,2.4f)); break;
                case "left-only": case "right-only":
                    var blockedSide=Scenario=="left-only"?1f:-1f;
                    Cube("QA_FRONT_WALL",origin+new Vector3(0,1f,LongHalf(bus)+2f),new Vector3(3.5f,2f,.4f));
                    Cube("QA_CLOSED_SIDE",origin+new Vector3(blockedSide*(SideHalf(bus)+1f),1f,2f),new Vector3(.4f,2f,7f));
                    break;
                case "recovery-clear": case "recovery-rear-blocked":
                    directRecovery=true;
                    Cube("QA_NOSE_STOP",origin+new Vector3(0,1f,LongHalf(small)+.22f),new Vector3(SideHalf(small)*2+1f,2f,.4f));
                    if(Scenario=="recovery-rear-blocked") Cube("QA_REAR_STOP",origin+new Vector3(0,1f,-LongHalf(small)-.22f),new Vector3(SideHalf(small)*2+1f,2f,.4f));
                    break;
                case "boundary-edge": Place(bus,new Vector3(0,0,75-LongHalf(bus)),0); Place(person,new Vector3(10,0,75-LongHalf(person)),0); break;
                case "boundary-corner": Place(bus,new Vector3(73-LongHalf(bus),0,73-LongHalf(bus)),45); Place(person,new Vector3(-74,0,74),-45); break;
                case "opposed-threats": case "threat-removed":
                    threatCount=2;
                    threats[0]=new LivingTrafficThreatSnapshot(origin+Vector3.left*5f,Vector3.zero,2f);
                    threats[1]=new LivingTrafficThreatSnapshot(origin+Vector3.right*5f,Vector3.zero,2f);
                    break;
                case "collision-prop":
                    var prop=Cube("QA_LIGHT_MOVABLE_PROP",origin+new Vector3(0,.3f,LongHalf(small)+2f),new Vector3(.4f,.6f,.4f));
                    var rb=prop.AddComponent<Rigidbody>(); rb.mass=.3f;
                    // Motor-only contact check: coordinator avoidance intentionally bypassed in this I fixture.
                    directRecovery=true;
                    break;
            }
            if(Scenario=="boundary-edge"||Scenario=="boundary-corner")
            {
                if (Environment.GetEnvironmentVariable("PB_BOUNDARY_TIGHT") == "1")
                {
                    Physics.SyncTransforms();
                    var box = (BoxCollider)Get(bus, "footprintCollider");
                    var offset = new Vector3(Scenario == "boundary-corner" ? 1080f - .16f - box.bounds.max.x : 0f,
                        0f, 1080f - .16f - box.bounds.max.z);
                    bus.Body.position += offset;
                    Physics.SyncTransforms();
                    Event("BOUNDARY_TIGHT_INITIAL_FIXTURE full physical box clearance=.16; no runtime reposition");
                }
                threatCount=participants.Length;
                for(int i=0;i<participants.Length;i++)
                {
                    var actor=participants[i];var forward=actor.MotionRig.WorldPlanarForward(actor.Body.rotation);
                    actor.Body.linearVelocity=forward*actor.Profile.FleeSpeed;
                    threats[i]=new LivingTrafficThreatSnapshot(actor.Body.position-forward*7f,Vector3.zero,2f);
                    Event("BOUNDARY_ONE_INITIAL_FLEE_INPUT id="+actor.StableInstanceId+" velocity="+V(actor.Body.linearVelocity)+" forward="+V(forward));
                }
            }
            if (IsContactScenario) PrepareContactFixture(person, cars);
            PrepareAdditionalHumanFixture();
            lifecycle=Scenario.StartsWith("lifecycle-",StringComparison.Ordinal);
            if(lifecycle || IsWheelDisable)PrepareExactLifecycleWheelBaseline();
            var coordinatorObject=new GameObject("QA_REAL_COORDINATOR");
            coordinatorObject.SetActive(false);
            ownedObjects.Add(coordinatorObject);
            coordinator=coordinatorObject.AddComponent<LivingTrafficCoordinator>();
            // Copy only the saved source roster opt-in to this isolated clone.
            // Production validation and the saved scene remain unchanged.
            Set(coordinator,"authoredCityVehicleCount",Get(session.LivingTrafficCoordinator,"authoredCityVehicleCount"));
            Set(coordinator,"authoredCityPersonCount",Get(session.LivingTrafficCoordinator,"authoredCityPersonCount"));
            coordinator.Configure(ObservedActors,session.LivingTrafficCoordinator.ObstacleMask);
            coordinatorObject.SetActive(true);
            coordinator.InitializeIfNeeded();
            coordinator.ResetAllRuntimeState();
            foreach(var a in participants)
            {
                var contacts=a.gameObject.AddComponent<MotionRepairIndependentContacts>();
                contacts.Driver=this; contacts.Actor=a;
            }
            Physics.SyncTransforms();
            Time.timeScale=1f;
        }

        private void PrepareCapture(LivingTrafficAgent[] source)
        {
            ObservedActors=source;
            participants=new[]{source.First(a=>a.Role==(Scenario.StartsWith("capture-person",StringComparison.Ordinal)?LivingTrafficRole.Person:LivingTrafficRole.Vehicle))};
            session.Resume(); session.SetMoveIntentOverride(Vector2.up); session.ResetTurboForValidation();
            session.SetTurboRequestForValidation(false);
            originalGeneration=FocusAgent.CollectibleBody.Generation;
            session.ScoreCommitted+=OnScore;
        }
        private void OnScore(RuntimeCollectibleBody body,int halfUnits)
        {
            if(!captureRewards.ContainsKey(body.StableInstanceId))captureRewards[body.StableInstanceId]=0;
            captureRewards[body.StableInstanceId]+=halfUnits;
            Event("SCORE id="+body.StableInstanceId+" generation="+body.Generation+" halfUnits="+halfUnits+" total="+session.ScoreHalfUnits);
            if(body==FocusAgent.CollectibleBody)hadCapture=true;
        }
        private void FixedUpdate()
        {
            if(Complete||trace==null)return;
            try
            {
                var t=Elapsed;
                if(IsProductionWorldContact)TickProductionWorldContact();
                else if(menuInputs != null) { }
                else if(IsProductionReaction) TickProductionReaction(t);
                else if(production)TickCapture(t);
                else
                {
                    if(lifecycle)TickLifecycle(t);
                    if(IsWheelDisable)TickWheelDisable(t);
                    if(Scenario=="disable-enable")
                    {
                        if(t>=2f&&stage<1){stage=1;FocusAgent.enabled=false;Event("DISABLE");}
                        if(t>=3f&&stage<2){stage=2;FocusAgent.enabled=true;Event("ENABLE");}
                    }
                    if(Scenario=="threat-removed"&&t>=3f&&threatCount>0){threatCount=0;Event("THREATS_REMOVED");}
                    if(IsContactScenario) TickContactInputs(t);
                    if(fixturePaused) return;
                    if(Scenario=="pursuit-person")TickPursuit();
                    if((lifecycle || IsWheelDisable) && stage<1 && FocusAgent.Role==LivingTrafficRole.Vehicle)
                        RemainingMotor(FocusAgent,Quaternion.AngleAxis(30f,Vector3.up)*Vector3.forward,FocusAgent.Profile.CruiseSpeed);
                    else if(IsHumanRoofScenario) TickHumanRoofInputMotors();
                    else if(TickRemainingInput(t)) { }
                    else if(TickAdditionalHumanInputs(t)) { }
                    else if(IsQueueInputScenario || Scenario=="person-blocked-car")TickQueueInputMotors();
                    else if(directHuman)TickHumanInputs(t);
                    else if(directRecovery)
                    {
                        foreach(var a in participants)
                        {
                            Prepare.Invoke(a,new object[]{Time.fixedTime});
                            Blocked.Invoke(a,new object[]{Scenario.StartsWith("recovery-",StringComparison.Ordinal)});
                            Decision.Invoke(a,new object[]{Vector3.forward,Scenario.StartsWith("recovery-",StringComparison.Ordinal)?0f:a.Profile.CruiseSpeed,Time.fixedDeltaTime});
                            Motor.Invoke(a,new object[]{Time.fixedDeltaTime,true});
                        }
                    }
                    else
                    {
                        // Measure only the real coordinator call, excluding reflection, CSV and QA camera work.
                        var activeReactions=participants.Count(a=>a.PersonReaction!=null && a.PersonReaction.State!=LivingTrafficPersonReactionState.None);
                        var before=GC.GetAllocatedBytesForCurrentThread();
                        MotionRepairCallbackProbe.BeginAllocationSample();
                        var stamp=System.Diagnostics.Stopwatch.GetTimestamp();
                        coordinator.TickFixed(Time.fixedTime,Time.fixedDeltaTime,true,boundary,threats,threatCount);
                        var elapsedTicks=System.Diagnostics.Stopwatch.GetTimestamp()-stamp;
                        var allocated=GC.GetAllocatedBytesForCurrentThread()-before;
                        var allocationEvents=MotionRepairCallbackProbe.EndAllocationSample();
                        var nativeCount=0;var nativeCapacity=0;
                        for(var index=0;index<coordinator.AgentCount;index++)
                        {nativeCount+=coordinator.DiagnosticFailureCount(index);nativeCapacity+=coordinator.DiagnosticFailureCapacity(index);}
                        tickProfile.WriteLine(F(t)+","+tick+","+activeReactions+","+participants.Length+","+(elapsedTicks*1000000.0/System.Diagnostics.Stopwatch.Frequency).ToString("R",Inv)+","+allocated+","+allocationEvents+","+nativeCount+","+nativeCapacity);
                        if(t>=1f){productionTickBytes+=allocated;measuredTicks++;}
                    }
                }
                Sample();SampleContactObservations();SampleAdditionalHumanObservations();SampleRemainingInput();tick++;
                if(menuInputs==null && t>=Duration)Finish();
            }
            catch(Exception ex){Fail(ex);}
        }
        private void TickPursuit()
        {
            var actorPosition=FocusAgent.Body.position;
            var before=pursuerPosition;
            var delta=actorPosition-before;delta.y=0;
            var distanceBefore=delta.magnitude;
            // Independent test input: react only to current measured separation. No production
            // prediction horizon, threat scoring, escape heading or future actor position is used.
            pursuerVelocity=distanceBefore>2f?delta.normalized*6.5f:Vector3.zero;
            pursuerPosition+=pursuerVelocity*Time.fixedDeltaTime;
            threats[0]=new LivingTrafficThreatSnapshot(pursuerPosition,pursuerVelocity,.75f);
            var nextStage=pursuerVelocity.sqrMagnitude>0?1:0;
            if(stage!=nextStage){stage=nextStage;Event(stage==1?"PURSUER_MOVING":"PURSUER_STOPPED");}
            pursuerMarker.transform.position=pursuerPosition+Vector3.up*.012f;
            var afterDelta=actorPosition-pursuerPosition;afterDelta.y=0;
            threatTrace.WriteLine(string.Join(",",new[]{F(Elapsed),tick.ToString(),FocusAgent.StableInstanceId,V(actorPosition),V(before),V(pursuerPosition),V(pursuerVelocity),F(.75f),F(2f),F(6.5f),F(distanceBefore),F(afterDelta.magnitude),B(stage==1)}));
        }
        private void TickHumanInputs(float t)
        {
            var nextStage=t<2f?0:1;
            if(stage!=nextStage){stage=nextStage;Event("HUMAN_INPUT_STAGE="+stage+" participantCount="+participants.Length);}
            var angle=0f;
            if(t>=2f)
            {
                if(Scenario=="human-plus45")angle=45f;
                else if(Scenario=="human-minus45")angle=-45f;
                else if(Scenario=="human-hold10")angle=90f;
                else if(Scenario=="human-plus179-noise")angle=179f+(t<2.2f?0f:(((int)((t-2.2f)/.1f)&1)==0?1f:-1f));
                else if(Scenario=="human-minus179-noise")angle=-179f+(t<2.2f?0f:(((int)((t-2.2f)/.1f)&1)==0?1f:-1f));
            }
            var heading=Quaternion.AngleAxis(angle,Vector3.up)*Vector3.forward;
            foreach(var a in participants)
            {
                Prepare.Invoke(a,new object[]{Time.fixedTime});
                Blocked.Invoke(a,new object[]{false});
                Decision.Invoke(a,new object[]{heading,a.Profile.CruiseSpeed,Time.fixedDeltaTime});
                if(Scenario=="human-backward-impulse"&&t>=2f&&!humanImpulseSent)
                {
                    var impulse=-a.MotionRig.WorldPlanarForward(a.Body.rotation)*3.2f;
                    Event("EXTERNAL_VELOCITY_IMPULSE id="+a.StableInstanceId+" deltaV="+V(impulse));
                    a.Body.AddForce(impulse,ForceMode.VelocityChange);
                }
                Motor.Invoke(a,new object[]{Time.fixedDeltaTime,true});
            }
            if(Scenario=="human-backward-impulse"&&t>=2f)humanImpulseSent=true;
        }
        private void TickLifecycle(float t)
        {
            var actor=FocusAgent;var b=actor.CollectibleBody;
            if(stage<1)
            {
                var vehicle=actor.Role==LivingTrafficRole.Vehicle;
                var reached=vehicle ? t>=.25f && actor.Body.linearVelocity.magnitude>=.15f && ObserveExactLifecycleWheels() : t>=1.5f;
                if(!reached)return;
                exactLifecycleFallAt=t;stage=1;
                ObserveExactLifecycleWheels("IMMEDIATE_BEFORE_FALLING");
                b.TransitionTo(CaptureLifecycleState.RimContact,Time.fixedTime);
                b.TransitionTo(CaptureLifecycleState.Falling,Time.fixedTime);
                ObserveExactLifecycleWheels("IMMEDIATE_AFTER_FALLING");Event("ENTER_FALLING actualWheelInput="+vehicle);
            }
            var since=t-exactLifecycleFallAt;
            if(stage==1 && since>=.5f){stage=2;b.TransitionTo(CaptureLifecycleState.CaptureCommitted,Time.fixedTime);b.Pool(Time.fixedTime);ObserveExactLifecycleWheels("IMMEDIATE_AFTER_POOL");Event("POOL");}
            if(stage==2 && since>=1f){stage=3;b.BeginReveal(b.Generation+1,Time.fixedTime,.5f);ObserveExactLifecycleWheels("IMMEDIATE_AFTER_BEGIN_REVEAL");Event("BEGIN_REVEAL");}
            if(stage==3)b.UpdateRevealVisual(Time.fixedTime);
            if(stage==3 && since>=1.6f){stage=4;b.CompleteReveal(Time.fixedTime);ObserveExactLifecycleWheels("IMMEDIATE_AFTER_COMPLETE_REVEAL");Event("COMPLETE_REVEAL");}
        }
        private void TickWheelDisable(float t)
        {
            if(stage<1 && t>=.25f && FocusAgent.Body.linearVelocity.magnitude>=.15f && ObserveExactLifecycleWheels())
            {
                stage=1;exactLifecycleFallAt=t;
                ObserveExactLifecycleWheels("IMMEDIATE_BEFORE_DISABLE");
                FocusAgent.enabled=false;
                ObserveExactLifecycleWheels("IMMEDIATE_AFTER_DISABLE");
                Event("COMPONENT_DISABLED actualSteerAndMotion=true pendingControl="+Get(FocusAgent,"vehicleManeuverControlled"));
            }
            if(stage==1 && t>=exactLifecycleFallAt+1f)
            {
                ObserveExactLifecycleWheels("IMMEDIATE_BEFORE_ENABLE");
                FocusAgent.enabled=true;stage=4;
                ObserveExactLifecycleWheels("IMMEDIATE_AFTER_ENABLE");
                Event("COMPONENT_ENABLED pendingControl="+Get(FocusAgent,"vehicleManeuverControlled"));
            }
        }
        private void TickCapture(float t)
        {
            var a=FocusAgent;var b=a.CollectibleBody;
            if(t<1.5f)
            {
                if(stage!=0){stage=0;Event("NO_TURBO_VALID_FIT");}
                session.SetApertureDiameterForValidation(Mathf.Max(4f,b.PlacementClearanceRadius*5f));
                session.SetAperturePositionForValidation(new Vector2(a.Body.position.x,a.Body.position.z));
            }
            else if(t<3f)
            {
                if(stage!=1){stage=1;session.SetTurboRequestForValidation(true);Event("TURBO_OVERSIZE_TARGET");}
                session.SetApertureDiameterForValidation(.15f);
                session.SetAperturePositionForValidation(new Vector2(a.Body.position.x,a.Body.position.z));
            }
            else if(!hadCapture)
            {
                if(Scenario=="capture-person-swing" && stage!=2)
                {
                    var human=Get(a.MotionRig,"humanoidBinding");
                    var feetGap=Mathf.Abs(Bone(human,"leftFoot").y-Bone(human,"rightFoot").y);
                    if(feetGap<.025f || a.Body.linearVelocity.magnitude<.5f)return;
                    Event("ACTUAL_SWING_CAPTURE_INPUT footHeightDifference="+F(feetGap)+" phase="+F((float)a.MotionRig.LibraryGaitPhase));
                }
                if(stage!=2){stage=2;session.ResetTurboForValidation();session.SetTurboRequestForValidation(true);Event("TURBO_VALID_CAPTURE");}
                session.SetApertureDiameterForValidation(Mathf.Max(4f,b.PlacementClearanceRadius*5f));
                if(b.State==CaptureLifecycleState.Grounded||b.State==CaptureLifecycleState.RimContact)
                    session.SetAperturePositionForValidation(new Vector2(a.Body.position.x,a.Body.position.z));
                if(b.State==CaptureLifecycleState.Falling&&!expirySent)
                {expirySent=true;session.SetMoveIntentOverride(Vector2.zero);session.SetTurboRequestForValidation(false);Event("TURBO_ENDED_AFTER_FALLING moveIntentReleased=true");}
            }
            if(hadCapture&&!duplicateAttempted)
            {
                duplicateAttempted=true;
                // Isolate a duplicate transaction replay from physical capture; it must never add score.
                // Production intentionally throws if its outer lifecycle guard is bypassed. Record it as expected input.
                var before=session.ScoreHalfUnits;
                try{Call(session,"CommitCollectible",b,Time.fixedTime);Event("DUPLICATE_RETURNED");}
                catch(TargetInvocationException ex){Event("DUPLICATE_REJECTED "+ex.InnerException?.GetType().Name+" "+ex.InnerException?.Message);}
                Event("DUPLICATE_SCORE_DELTA="+(session.ScoreHalfUnits-before));
            }
        }
        private void Sample()
        {
            SampleLocalPoses("FIXED_SAMPLE");
            foreach(var a in participants)
            {
                var p=a.Body.position;var v=a.Body.linearVelocity;var f=a.MotionRig.WorldPlanarForward(a.Body.rotation);
                if (Scenario == "boundary-edge" || Scenario == "boundary-corner")
                {
                    var box = (BoxCollider)Get(a, "footprintCollider");
                    var minimum = float.PositiveInfinity;
                    for (var ci = 0; ci < 8; ci++)
                    {
                        var corner = box.transform.TransformPoint(box.center + Vector3.Scale(box.size * .5f,
                            new Vector3((ci & 1) == 0 ? -1f : 1f, (ci & 2) == 0 ? -1f : 1f,
                                (ci & 4) == 0 ? -1f : 1f)));
                        minimum = Mathf.Min(minimum, Mathf.Min(Mathf.Min(corner.x - 920f, 1080f - corner.x),
                            Mathf.Min(corner.z - 920f, 1080f - corner.z)));
                    }
                    Event("BOUNDARY_PHYSICAL_SAMPLE id=" + a.StableInstanceId + " minimum=" + F(minimum) +
                        " constraints=" + (int)a.Body.constraints + " yaw=" + F(a.Body.angularVelocity.y));
                }
                var human=Get(a.MotionRig,"humanoidBinding");
                var lf=Bone(human,"leftFoot");var lt=Bone(human,"leftToe");var rf=Bone(human,"rightFoot");var rt=Bone(human,"rightToe");
                if(human!=null){var front=lt-lf+rt-rf;front.y=0;if(front.sqrMagnitude>.00000001f)f=front.normalized;}
                var cmd=(Vector3)Get(a,"targetPlanarVelocity");
                var pair=coordinator==null?1f:((float[])Get(coordinator,"pairSpeedScale"))[a.CoordinatorOrder];
                var bypass=coordinator==null?0:((int[])Get(coordinator,"bypassSides"))[a.CoordinatorOrder];
                trace.WriteLine(string.Join(",",new[]{F(Elapsed),tick.ToString(),Scenario,stage.ToString(),a.CoordinatorOrder.ToString(),a.StableInstanceId,a.Role.ToString(),a.CollectibleBody.Generation.ToString(),a.CollectibleBody.State.ToString(),a.IsMotorEligible?"1":"0",V(p),V(v),F(f.x),F(f.z),F(a.Body.angularVelocity.y*Mathf.Rad2Deg),F(Vector3.Dot(a.Body.rotation*Vector3.up,Vector3.up)),F(cmd.x),F(cmd.z),B((bool)Get(a,"obstacleBlocked")),B((float)Get(a,"recoveryEndsAt")>Time.fixedTime),F((float)Get(a,"stuckDemandSeconds")),F((float)Get(a,"recoveryEndsAt")),F((float)Get(a,"recoveryCooldownUntil")),F(pair),bypass.ToString(),F((float)a.MotionRig.LibraryGaitPhase),F(a.MotionRig.LibraryGaitWeight),((int)a.Body.constraints).ToString(),B(a.Body.isKinematic),V(lf),V(lt),V(rf),V(rt),session.ScoreHalfUnits.ToString()}));
                var bindings=Get(a.MotionRig,"wheelBindings") as Array;
                if(bindings!=null)
                    for(int wi=0;wi<bindings.Length;wi++)
                    {
                        var binding=bindings.GetValue(wi);var wheel=Get(binding,"wheelTransform") as Transform;
                        if(wheel==null)continue;
                        var q=wheel.localRotation;var wp=wheel.position;
                        var centre=wheel.TransformPoint((Vector3)Get(binding,"wheelLocalCentre"));
                        wheels.WriteLine(string.Join(",",new[]{F(Elapsed),tick.ToString(),a.StableInstanceId,a.MotionRig.Kind.ToString(),wi.ToString(),F((float)Get(binding,"radiusMetres")),B((bool)Get(binding,"steerable")),F((float)Get(binding,"rollDirection")),F((float)Get(binding,"accumulatedRollDegrees")),F((float)Get(a.MotionRig,"currentSteeringDegrees")),F(q.x),F(q.y),F(q.z),F(q.w),V(wp),V(centre)}));
                    }
                foreach(var other in participants)
                {
                    if(other.CoordinatorOrder<=a.CoordinatorOrder||!other.gameObject.activeInHierarchy||!a.gameObject.activeInHierarchy)continue;
                    var ca=a.GetComponent<BoxCollider>();var cb=other.GetComponent<BoxCollider>();
                    if(Physics.ComputePenetration(ca,ca.transform.position,ca.transform.rotation,cb,cb.transform.position,cb.transform.rotation,out var direction,out var depth)&&depth>.02f)
                        Event("PAIR_PENETRATION "+a.StableInstanceId+" "+other.StableInstanceId+" depth="+F(depth));
                }
            }
        }
        public void Contact(LivingTrafficAgent a,Collision c)
        {
            if(Complete)return;
            Event("CONTACT "+a.StableInstanceId+" other="+c.collider.name+" impulse="+V(c.impulse)+" relative="+V(c.relativeVelocity));
            ContactDetails(a,c);
        }
        private void Place(LivingTrafficAgent a,Vector3 relative,float yaw)
        {
            if(!a.gameObject.activeSelf)a.gameObject.SetActive(true);
            a.CollectibleBody.ResetToSpawn(Time.fixedTime);
            var localFront=a.MotionRig.WorldPlanarForward(Quaternion.identity);
            var rotation=Quaternion.AngleAxis(yaw+Vector3.SignedAngle(localFront,Vector3.forward,Vector3.up),Vector3.up);
            var box=a.GetComponent<BoxCollider>();var scale=box.transform.lossyScale;
            var y=box.size.y*Mathf.Abs(scale.y)*.5f-box.center.y*scale.y+.005f;
            var p=origin+relative+Vector3.up*y;
            a.Body.position=p;a.Body.rotation=rotation;a.transform.SetPositionAndRotation(p,rotation);
            a.Body.linearVelocity=Vector3.zero;a.Body.angularVelocity=Vector3.zero;
            // The only authored datum adapted on a clone is its fixture spawn pose; needed so Pool/Reveal
            // restores this test placement rather than teleporting back into the inactive original scene.
            Set(a.CollectibleBody,"spawnPosition",p);Set(a.CollectibleBody,"spawnRotation",rotation);
            a.ResetRuntimeState();
        }
        private float LongHalf(LivingTrafficAgent a)=>Support(a,a.MotionRig.WorldPlanarForward(a.transform.rotation));
        private float SideHalf(LivingTrafficAgent a)=>Support(a,Vector3.Cross(Vector3.up,a.MotionRig.WorldPlanarForward(a.transform.rotation)));
        private static float Support(LivingTrafficAgent a,Vector3 axis)
        {
            var c=a.GetComponent<BoxCollider>();var s=Vector3.Scale(c.size,c.transform.lossyScale)*.5f;
            return Mathf.Abs(Vector3.Dot(axis,c.transform.right)*s.x)+Mathf.Abs(Vector3.Dot(axis,c.transform.up)*s.y)+Mathf.Abs(Vector3.Dot(axis,c.transform.forward)*s.z);
        }
        private GameObject Cube(string name,Vector3 position,Vector3 size)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;go.transform.position=position;go.transform.localScale=size;ownedObjects.Add(go);
            Event("OBSTACLE "+name+" position="+V(position)+" size="+V(size));return go;
        }
        private void Finish()
        {
            if((lifecycle || IsWheelDisable) && stage!=4)Event("INPUT_NOT_REACHED actual_steer_then_complete_lifecycle");
            if(Scenario.StartsWith("capture-",StringComparison.Ordinal) && !hadCapture)Event("INPUT_NOT_REACHED target_physical_capture");
            if(IsProductionReaction && Scenario.StartsWith("production-reaction-capture-",StringComparison.Ordinal) && productionReactionCaptureCount<2)
                Event("INPUT_NOT_REACHED two_physical_capture_generations count="+productionReactionCaptureCount+" requestReached="+productionReactionStarted);
            CompleteRemainingInputObservations();
            Event("COMPLETED ticks="+tick+" elapsed="+F(Elapsed)+" measuredCoordinatorTicks="+measuredTicks+" coordinatorManagedBytes="+productionTickBytes);
            if(production)Event("CAPTURE_SUMMARY id="+FocusAgent.StableInstanceId+" initialGeneration="+originalGeneration+" observedRewardHalfUnits="+(captureRewards.TryGetValue(FocusAgent.StableInstanceId,out var reward)?reward:0)+" expectedPerCapture="+FocusAgent.RewardOverrideHalfUnits+" captured="+hadCapture+" afterFallingTurboEnded="+expirySent);
            tickProfile?.Flush();tickProfile?.Dispose();tickProfile=null;CloseAdditionalHumanObservations();CloseContactObservations();CloseRemainingInputObservations();
            Complete=true;trace.Flush();trace.Dispose();wheels.Flush();wheels.Dispose();threatTrace?.Flush();threatTrace?.Dispose();events.Flush();events.Dispose();
            if(production)session.ScoreCommitted-=OnScore;
            enabled=false;
        }
        private void Fail(Exception ex){tickProfile?.Flush();tickProfile?.Dispose();tickProfile=null;CloseAdditionalHumanObservations();CloseContactObservations();CloseRemainingInputObservations();Failure=ex.ToString();Event("HARNESS_FAILURE "+Failure);Complete=true;trace?.Flush();trace?.Dispose();wheels?.Flush();wheels?.Dispose();threatTrace?.Flush();threatTrace?.Dispose();events?.Dispose();if(production&&session!=null)session.ScoreCommitted-=OnScore;enabled=false;}
        private void Event(string value){events?.WriteLine("t="+F(Elapsed)+" tick="+tick+" "+value);}
        private void OnDestroy(){tickProfile?.Flush();tickProfile?.Dispose();tickProfile=null;CloseAdditionalHumanObservations();CloseContactObservations();CloseRemainingInputObservations();if(!Complete){trace?.Dispose();wheels?.Dispose();threatTrace?.Dispose();events?.Dispose();}if(production&&session!=null)session.ScoreCommitted-=OnScore;if(pursuerMaterial!=null)Object.Destroy(pursuerMaterial);}
        public void DisposeFixture()
        {
            if(!Complete)throw new InvalidOperationException("Do not delete a fixture while measurements are active.");
            foreach(var go in ownedObjects)if(go!=null){go.SetActive(false);Object.Destroy(go);}
            if(pursuerMaterial!=null){Object.Destroy(pursuerMaterial);pursuerMaterial=null;}
            // Restore by leaving Play Mode/reloading the saved scene. Do not reactivate changed originals here.
        }
        private static object Get(object target,string name)=>target?.GetType().GetField(name,Fields)?.GetValue(target);
        private static void Set(object target,string name,object value)=>target.GetType().GetField(name,Fields).SetValue(target,value);
        private static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,Fields).Invoke(target,args);
        private static Vector3 Bone(object human,string name) { var t=Get(human,name) as Transform; return t!=null?t.position:Vector3.zero; }
        private static string F(float n)=>n.ToString("R",Inv);
        private static string V(Vector3 v)=>F(v.x)+","+F(v.y)+","+F(v.z);
        private static string B(bool b)=>b?"1":"0";
    }
    public sealed class MotionRepairIndependentContacts : MonoBehaviour
    {
        public MotionRepairIndependentScenarios Driver;
        public LivingTrafficAgent Actor;
        private void OnCollisionEnter(Collision c)=>Driver?.Contact(Actor,c);
    }
}
#endif
