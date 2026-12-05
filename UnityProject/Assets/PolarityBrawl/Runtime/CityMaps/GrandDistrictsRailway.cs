using System;
using System.Collections.Generic;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Four saved physical consists share a FIFO flat crossing. No runtime cloning.</summary>
    [DisallowMultipleComponent]
    public sealed class GrandDistrictsRailway : MonoBehaviour
    {
        public const float CruiseSpeed = 9f;
        public const float StationDwell = 10f;
        // Platform centre; station buildings remain at signed168m.
        public const float StationCentreDistance = 170.75f;
        private const float Acceleration = 8f;
        private const float Endpoint = 400f;
        private const float RoadStopLine = 20f;
        [Serializable] public sealed class Part
        {
            public RuntimeCollectibleBody body;
            public float behindHead;
            public Vector3 visualCenterOffset;
            public Vector3 visualSize;
            public Quaternion rotation;
        }
        [Serializable] public sealed class Consist
        {
            public string id;
            public Vector3 direction;
            public Vector3 trackOrigin;
            public Part[] parts;
            public float initialPhase;
            [NonSerialized] public float phase, dwellUntil, recoveryAt;
            [NonSerialized] public int nextStation, loops, stops;
            [NonSerialized] public bool dwelling, queued;
            [NonSerialized] public float[] clearSince;
        }
        [SerializeField] private PolarityArenaSession session;
        [SerializeField] private Consist[] consists = Array.Empty<Consist>();
        [SerializeField] private Camera[] observers = Array.Empty<Camera>();
        [SerializeField] private Collider[] supports = Array.Empty<Collider>();
        private readonly Queue<int> waiting = new Queue<int>();
        private readonly Collider[] overlaps = new Collider[128];
        private readonly RaycastHit[] supportHits = new RaycastHit[16];
        private readonly Dictionary<Collider,Bounds> supportBounds=new Dictionary<Collider,Bounds>();
        private Plane[][] planes;
        private int crossingOwner = -1;
        private bool externalSimulation;
        private Func<Bounds, float, bool> externalClearance;
        private Func<IReadOnlyList<GrandDistrictsRestoreRequest>, float, bool> externalCommit;
        private readonly GrandDistrictsRestoreRequest[] restoreBatch = new GrandDistrictsRestoreRequest[1];
        private bool initialized;
        private bool resetRequested;
        private LivingTrafficAgent[] roadAgents;
        public IReadOnlyList<Consist> Consists => consists;
        public int CrossingOwner => crossingOwner;
        public int WaitingCount => waiting.Count;

        public void Configure(PolarityArenaSession owner, Consist[] saved, Camera[] cameras, Collider[] persistentSupports)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Save railways before play.");
            session = owner; consists = saved; observers = cameras; supports = persistentSupports;
            ValidateOrThrow();
        }

        public void ValidateOrThrow()
        {
            if (session == null || consists == null || consists.Length != 4 || supports == null || supports.Length == 0)
                throw new InvalidOperationException("Four consists and persistent supports are required.");
            var identities = new HashSet<string>();
            foreach (var c in consists)
            {
                if (c == null || c.parts == null || c.parts.Length != 3 || !identities.Add(c.id) ||
                    Mathf.Abs(c.direction.y) > .001f || Mathf.Abs(c.direction.sqrMagnitude - 1) > .001f)
                    throw new InvalidOperationException("Invalid saved consist.");
                foreach (var p in c.parts)
                    if (p == null || p.body == null || p.body.gameObject.scene != gameObject.scene ||
                        !identities.Add(p.body.StableInstanceId) || p.behindHead < 0 ||
                        p.visualSize.x <= 0 || p.visualSize.y <= 0 || p.visualSize.z <= 0 ||
                        p.body.GetComponent<GrandDistrictsRailPart>()?.Railway != this)
                        throw new InvalidOperationException("Invalid independent railway slot.");
            }
        }

        private void Start()
        {
            ValidateOrThrow();ResetSimulation();
            foreach(var c in consists)foreach(var p in c.parts)p.body.LocomotionOwnershipRevoked+=ObserveReset;
        }
        private void ObserveReset(CaptureLifecycleState state)
        {
            // ResetToSpawn explicitly revokes old motor ownership as Grounded.
            // Capture transitions revoke ownership using their non-grounded state.
            if(state==CaptureLifecycleState.Grounded)resetRequested=true;
        }
        private void OnDestroy()
        {
            foreach(var c in consists)foreach(var p in c.parts)if(p.body!=null)p.body.LocomotionOwnershipRevoked-=ObserveReset;
        }

        public void ResetSimulation()
        {
            crossingOwner = -1; waiting.Clear();
            resetRequested=false;
            supportBounds.Clear();foreach(var support in supports)if(support!=null)supportBounds[support]=support.bounds;
            foreach (var c in consists)
            {
                c.phase = c.initialPhase; c.dwelling = c.queued = false;
                c.nextStation = 0; c.dwellUntil = c.recoveryAt = 0; c.loops = c.stops = 0;
                c.clearSince = new float[c.parts.Length]; Array.Fill(c.clearSince, -1f);
            }
            planes = new Plane[observers.Length][];
            for (var i = 0; i < planes.Length; i++) planes[i] = new Plane[6];
            initialized = true;
        }

        /// <summary>The server adapter installs its validated all-observer clearance query.</summary>
        public void SetExternalSimulation(bool enabled, Func<Bounds, float, bool> clearance,
            Func<IReadOnlyList<GrandDistrictsRestoreRequest>, float, bool> commit = null)
        {
            externalSimulation = enabled;
            externalClearance = enabled ? clearance : null;
            externalCommit = enabled ? commit : null;
            foreach (var consist in consists)
                if (consist.clearSince != null) Array.Fill(consist.clearSince, -1f);
        }

        private void FixedUpdate()
        {
            if (!externalSimulation && session.GameplaySimulationActive)
                Tick(Time.fixedTime, Time.fixedDeltaTime);
        }

        public void TickExternal(float now, float deltaTime)
        {
            if (!externalSimulation) throw new InvalidOperationException("External rail ownership is not active.");
            Tick(now, deltaTime);
        }

        private void Tick(float now, float dt)
        {
            if (!initialized || resetRequested) ResetSimulation();
            if (!float.IsFinite(now) || !float.IsFinite(dt) || dt <= 0 || dt > .25f) return;
            if (!externalSimulation)
                for (var i = 0; i < observers.Length; i++)
                    if (observers[i] != null && observers[i].isActiveAndEnabled)
                        GeometryUtility.CalculateFrustumPlanes(observers[i], planes[i]);
            for (var i = 0; i < consists.Length; i++) UpdatePhase(consists[i]);
            if (crossingOwner >= 0 && ClearedCrossing(consists[crossingOwner])) crossingOwner = -1;
            for (var i = 0; i < consists.Length; i++)
            {
                var c = consists[i];
                if (!c.queued && i != crossingOwner && HasSurvivors(c) && Front(c) > -80 && Back(c) < 18)
                { c.queued = true; waiting.Enqueue(i); }
            }
            while (crossingOwner < 0 && waiting.Count > 0)
            {
                var next = waiting.Dequeue(); consists[next].queued = false;
                if (HasSurvivors(consists[next]) && Back(consists[next]) < 18) crossingOwner = next;
            }
            for (var i = 0; i < consists.Length; i++)
            {
                var c = consists[i];
                var speed = ResolveSpeed(c, i, now);
                foreach (var p in c.parts) Drive(c, p, speed, dt);
                TryTransfer(c, now);
                RestoreOnePart(c, now);
            }
        }

        private static bool Survives(Part p) => p.body.gameObject.activeInHierarchy &&
            p.body.State != CaptureLifecycleState.Pooled && p.body.State != CaptureLifecycleState.CaptureCommitted;
        private static bool HasSurvivors(Consist c) { foreach (var p in c.parts) if (Survives(p)) return true; return false; }
        private static bool Grounded(Part p) => Survives(p) && p.body.State == CaptureLifecycleState.Grounded &&
            !p.body.IsRevealInProgress && !p.body.Body.isKinematic;
        private static float Coordinate(Consist c, Vector3 point) => Vector3.Dot(point - c.trackOrigin, c.direction);
        private static float Extent(Consist c, Bounds b) => Mathf.Abs(c.direction.x) * b.extents.x + Mathf.Abs(c.direction.z) * b.extents.z;
        private static float Front(Consist c)
        {
            var value = float.NegativeInfinity;
            foreach (var p in c.parts) if (Survives(p)) { var b = p.body.WorldBounds; value = Mathf.Max(value, Coordinate(c,b.center) + Extent(c,b)); }
            return value;
        }
        private static float Back(Consist c)
        {
            var value = float.PositiveInfinity;
            foreach (var p in c.parts) if (Survives(p)) { var b = p.body.WorldBounds; value = Mathf.Min(value, Coordinate(c,b.center) - Extent(c,b)); }
            return value;
        }
        private static bool ClearedCrossing(Consist c) => !HasSurvivors(c) || Back(c) > 18;
        private static void UpdatePhase(Consist c)
        {
            var value = float.PositiveInfinity;
            foreach (var p in c.parts) if (Grounded(p)) value = Mathf.Min(value, Coordinate(c,p.body.Body.position) + p.behindHead);
            if (float.IsFinite(value)) c.phase = value;
        }

        private float ResolveSpeed(Consist c, int index, float now)
        {
            if (!HasSurvivors(c)) return 0;
            if (c.dwelling)
            {
                if (now < c.dwellUntil) return 0;
                c.dwelling = false; c.nextStation++;
            }
            var stopDistance = Endpoint - c.phase;
            if (index != crossingOwner && Back(c) < 18) stopDistance = Mathf.Min(stopDistance, -18 - Front(c));
            if (c.nextStation < 2)
            {
                var station = (c.nextStation == 0 ? -StationCentreDistance : StationCentreDistance)
                    - AuthoredCentreOffset(c);
                var distance = station - c.phase;
                stopDistance = Mathf.Min(stopDistance, distance);
                if (distance <= .2f && Slow(c))
                { c.dwelling = true; c.dwellUntil = now + StationDwell; c.stops++; return 0; }
            }
            stopDistance = Mathf.Min(stopDistance, OccupiedRoadStopDistance(c));
            return Mathf.Min(CruiseSpeed, Mathf.Sqrt(2 * Acceleration * Mathf.Max(0, stopDistance - .1f)));
        }

        private static float AuthoredCentreOffset(Consist c)
        {
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            // Keep the full formation's stop anchor after capture of any part.
            foreach (var part in c.parts)
            {
                var centre = -part.behindHead + Vector3.Dot(part.visualCenterOffset, c.direction);
                var extent = (Mathf.Abs(c.direction.x) * part.visualSize.x
                    + Mathf.Abs(c.direction.z) * part.visualSize.z) * .5f;
                low = Mathf.Min(low, centre - extent);
                high = Mathf.Max(high, centre + extent);
            }
            return (low + high) * .5f;
        }

        private float OccupiedRoadStopDistance(Consist c)
        {
            // A road user admitted before the warning must finish crossing.
            // Slow pedestrians and a long loaded truck cannot be protected by
            // a fixed warning interval alone. Hold the approaching train with
            // its normal physical brake until both tracks are clear.
            if (roadAgents == null)
            {
                var found = new List<LivingTrafficAgent>();
                foreach (var root in gameObject.scene.GetRootGameObjects())
                    found.AddRange(root.GetComponentsInChildren<LivingTrafficAgent>(true));
                roadAgents = found.ToArray();
            }
            var front = Front(c);
            var cross = new Vector3(-c.direction.z, 0, c.direction.x);
            var stopDistance = float.PositiveInfinity;
            for (var crossing = -139.2f; crossing < 140f; crossing += 278.4f)
            {
                var gap = crossing - 19f - front;
                if (gap < -.1f || gap > 40f) continue;
                foreach (var agent in roadAgents)
                {
                    if (agent == null || !agent.IsMotorEligible) continue;
                    var bounds = agent.CollectibleBody.WorldBounds;
                    var along = Coordinate(c, bounds.center);
                    if (Mathf.Abs(along - crossing) > 17f + Extent(c, bounds)) continue;
                    var across = Vector3.Dot(bounds.center, cross);
                    var half = Mathf.Abs(cross.x) * bounds.extents.x + Mathf.Abs(cross.z) * bounds.extents.z;
                    var occupied = Mathf.Abs(across) <= 10f + half;
                    var route = agent.GetComponent<GrandDistrictsTrafficZone>();
                    var approaching = Vector3.Dot(agent.MotorForward, cross);
                    var admitted = route != null && !route.IsWaitingForRailway &&
                        Mathf.Abs(across) < RoadStopLine && Mathf.Abs(approaching) > .5f && across * approaching < 0;
                    // Preserve an already admitted road user's complete approach,
                    // not only its last metres inside the physical track envelope.
                    // Otherwise a train restarts into a gap between two cars.
                    if (!occupied && !admitted) continue;
                    stopDistance = Mathf.Min(stopDistance, gap);
                    break;
                }
            }
            return stopDistance;
        }
        private static bool Slow(Consist c)
        {
            foreach (var p in c.parts) if (Grounded(p) && p.body.Body.linearVelocity.sqrMagnitude > .16f) return false;
            return true;
        }

        private void Drive(Consist c, Part p, float speed, float dt)
        {
            if (!Grounded(p)) return;
            var rb = p.body.Body;
            if (Mathf.Abs(rb.linearVelocity.y) > .6f || Vector3.Dot(rb.rotation * Vector3.up, Vector3.up) < .94f || !Supported(p)) return;
            var target = c.trackOrigin + c.direction * (c.phase - p.behindHead);
            var correction = target - rb.position; correction.y = 0;
            // The rear-most surviving slot owns phase. A leading part must be able
            // to stop for a delayed wagon; a small additive correction cannot
            // counter cruise speed and lets the locomotive leave the consist.
            var longitudinal = Vector3.Dot(correction, c.direction);
            var lateral = correction - c.direction * longitudinal;
            var desired = c.direction * Mathf.Clamp(speed + longitudinal * 2f, -3f, speed)
                + Vector3.ClampMagnitude(lateral * 2f, 3f);
            var current = rb.linearVelocity; current.y = 0;
            rb.AddForce(Vector3.ClampMagnitude((desired - current) / dt, Acceleration), ForceMode.Acceleration);
            var angle = Mathf.DeltaAngle(rb.rotation.eulerAngles.y, p.rotation.eulerAngles.y) * Mathf.Deg2Rad;
            rb.AddTorque(Vector3.up * Mathf.Clamp(angle * 8 - rb.angularVelocity.y * 3, -4, 4), ForceMode.Acceleration);
        }

        private bool Supported(Part p)
        {
            var b = p.body.WorldBounds;
            if (!externalSimulation)
            {
                var hole = session.AperturePosition; var closest = b.ClosestPoint(new Vector3(hole.x,b.center.y,hole.z));
                var dx=closest.x-hole.x; var dz=closest.z-hole.z;
                if (dx*dx+dz*dz < session.VisualDiameter*session.VisualDiameter*.25f) return false;
            }
            // A mildly tilted long body can have its conservative AABB bottom
            // below the floor while its actual contact geometry is supported.
            // A ray starting there is inside the floor collider and misses it.
            // Cast through the complete body from above, then accept only the
            // explicitly saved static supports (never another wagon).
            var start = new Vector3(b.center.x,b.max.y+.15f,b.center.z);
            var count = gameObject.scene.GetPhysicsScene().Raycast(start,Vector3.down,supportHits,b.size.y+.35f,~0,QueryTriggerInteraction.Ignore);
            for(var i=0;i<count;i++) foreach(var support in supports)
                if(supportHits[i].collider==support && supportHits[i].normal.y>.8f) return true;
            return false;
        }

        private void TryTransfer(Consist c, float now)
        {
            if (c.phase < Endpoint-.25f || !Slow(c) || crossingOwner>=0 && consists[crossingOwner]==c) return;
            var delta = -c.direction * (Endpoint*2);
            foreach (var p in c.parts)
            {
                if (!Survives(p)) continue;
                if (!Grounded(p)) return;
                var from=p.body.VisibleWorldBounds; var to=from; to.center+=delta;
                if (!Unobserved(from,now) || !VolumeClear(to,p.body,now)) return;
            }
            foreach(var p in c.parts) if(Survives(p))
            {
                var rb=p.body.Body; rb.position+=delta; p.body.transform.position=rb.position;
                rb.linearVelocity=Vector3.zero; rb.angularVelocity=Vector3.zero;
            }
            c.phase-=Endpoint*2; c.nextStation=0; c.dwelling=false; c.loops++;
            Array.Fill(c.clearSince,-1f); Physics.SyncTransforms();
        }

        private void RestoreOnePart(Consist c,float now)
        {
            if(now<c.recoveryAt)return;
            for(var i=0;i<c.parts.Length;i++)
            {
                var p=c.parts[i]; var body=p.body;
                if(body.State!=CaptureLifecycleState.Pooled || !body.ScoreCommitted || body.IsRevealInProgress || now-body.StateEnteredAt<2)
                { c.clearSince[i]=-1;continue; }
                var target=c.trackOrigin+c.direction*(c.phase-p.behindHead);
                var bounds=new Bounds(target+p.visualCenterOffset,p.visualSize);
                if(!VolumeClear(bounds,body,now)){c.clearSince[i]=-1;continue;}
                if(c.clearSince[i]<0)c.clearSince[i]=now;
                if(now-c.clearSince[i]<.2f)continue;
                restoreBatch[0]=new GrandDistrictsRestoreRequest(body);
                if(!restoreBatch[0].IsCurrent || externalSimulation && (externalCommit==null || !externalCommit(restoreBatch,now)))
                {c.clearSince[i]=-1;continue;}
                body.BeginReveal(body.Generation+1,now,.01f);body.CompleteReveal(now);
                body.transform.SetPositionAndRotation(target,p.rotation);body.Body.position=target;body.Body.rotation=p.rotation;
                body.Body.linearVelocity=Vector3.zero;body.Body.angularVelocity=Vector3.zero;
                c.clearSince[i]=-1;c.recoveryAt=now+.2f;Physics.SyncTransforms();return;
            }
        }

        private bool Unobserved(Bounds bounds,float now)
        {
            if(externalSimulation)return externalClearance!=null && externalClearance(bounds,now);
            if(observers.Length==0)return false;
            bounds.Expand(2);
            for(var i=0;i<observers.Length;i++)
                if(observers[i]==null || !observers[i].isActiveAndEnabled || GeometryUtility.TestPlanesAABB(planes[i],bounds))return false;
            return true;
        }
        private bool VolumeClear(Bounds bounds,RuntimeCollectibleBody own,float now)
        {
            if(!Unobserved(bounds,now))return false;
            if(!externalSimulation)
            {
                var hole=session.AperturePosition; var closest=bounds.ClosestPoint(new Vector3(hole.x,bounds.center.y,hole.z));
                var dx=closest.x-hole.x;var dz=closest.z-hole.z;
                if(dx*dx+dz*dz <= Mathf.Pow(session.VisualDiameter*.5f+1,2))return false;
            }
            bool hasSupport=false;
            foreach(var support in supports) if(support!=null && support.enabled && support.gameObject.activeInHierarchy &&
                supportBounds.TryGetValue(support,out var original) &&
                (original.center-support.bounds.center).sqrMagnitude<.000001f &&
                (original.size-support.bounds.size).sqrMagnitude<.000001f &&
                Mathf.Abs(support.bounds.max.y-bounds.min.y)<.05f &&
                support.bounds.min.x<=bounds.min.x && support.bounds.max.x>=bounds.max.x &&
                support.bounds.min.z<=bounds.min.z && support.bounds.max.z>=bounds.max.z) hasSupport=true;
            if(!hasSupport)return false;
            var count=gameObject.scene.GetPhysicsScene().OverlapBox(bounds.center,bounds.extents+Vector3.one*.05f,overlaps,Quaternion.identity,~0,QueryTriggerInteraction.Ignore);
            if(count==overlaps.Length)return false;
            for(var i=0;i<count;i++)
            {
                var other=overlaps[i];if(other==null || other.GetComponentInParent<RuntimeCollectibleBody>()==own)continue;
                bool support=false;foreach(var candidate in supports)if(other==candidate)support=true;
                if(!support)return false;
            }
            return true;
        }

        public bool IsRoadCrossingBlocked(Vector3 position,Vector3 travelDirection,float brakingDistance,bool alreadyWaiting=false)
        {
            foreach(var c in consists) foreach(var p in c.parts) if(Survives(p))
            {
                var cross=new Vector3(-c.direction.z,0,c.direction.x);
                if(Mathf.Abs(Vector3.Dot(travelDirection,cross))<.5f)continue;
                // A newly warned road user past the stop line was already
                // admitted and must clear; the train's occupied-road brake waits
                // for it. Once a road user has begun waiting, crossing this line
                // while decelerating cannot cancel its stop command.
                var across = Mathf.Abs(Vector3.Dot(position, cross));
                if(!alreadyWaiting && across<RoadStopLine)continue;
                if(Vector3.Dot(position,cross)*Vector3.Dot(travelDirection,cross)>=0)continue;
                var b=p.body.WorldBounds;
                // Both opposed tracks share one approach boundary. A ray into
                // the current train's narrow hull moves the warning by 8 m when
                // the train is on the far track, often behind the admission line.
                // The longitudinal envelope still provides about ten seconds
                // at 9 m/s; braking distance is measured from the common stop line.
                if(Mathf.Abs(Coordinate(c,position)-Coordinate(c,b.center))<=Extent(c,b)+80f &&
                    across<=RoadStopLine+brakingDistance)return true;
            }
            return false;
        }
    }
}
