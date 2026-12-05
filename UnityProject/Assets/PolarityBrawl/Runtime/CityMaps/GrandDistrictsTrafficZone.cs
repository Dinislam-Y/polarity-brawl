using System;
using System.Linq;
using PolarityBrawl.Core;
using UnityEngine;

namespace PolarityBrawl.Runtime.CityMaps
{
    /// <summary>Saved dry, convex movement volume for a fourth-map traffic agent.</summary>
    [DisallowMultipleComponent]
    public sealed class GrandDistrictsTrafficZone : MonoBehaviour
    {
        [SerializeField] private Vector2[] dryBoundary = Array.Empty<Vector2>();
        [SerializeField] private Vector2[] pedestrianRoute = Array.Empty<Vector2>();
        [SerializeField] private bool vehicleRoute;
        [SerializeField] private float routeHalfWidth;
        [SerializeField] private float vehicleDeckHalfWidth = 10.8f;
        [SerializeField] private float vehicleCornerRadius;
        private Vector2[] roundedPath;
        private ConvexArenaBoundary boundary;
        private ConvexArenaBoundary segmentBoundary;
        private int boundaryWaypoint=-1;
        private int routeGeneration = -1;
        private int nextWaypoint;
        private int junction = -1;

        public int NextWaypoint => nextWaypoint;
        public int RouteWaypointCount => pedestrianRoute.Length;
        internal bool IsWaitingForRailway { get; set; }
        public float RoutePriority => pedestrianRoute.Length == 0 ? float.PositiveInfinity : pedestrianRoute[0].sqrMagnitude;

        public bool SharesRouteWith(GrandDistrictsTrafficZone other)
        {
            if (other == null || vehicleRoute != other.vehicleRoute || pedestrianRoute.Length != other.pedestrianRoute.Length) return false;
            for (var i = 0; i < pedestrianRoute.Length; i++)
                if (pedestrianRoute[i] != other.pedestrianRoute[i]) return false;
            return true;
        }

        public float ForwardDistance(Vector3 from, Vector3 to)
        {
            float Progress(Vector3 position)
            {
                var p = new Vector2(position.x, position.z);
                var best = float.PositiveInfinity;
                var progress = 0f;
                var traversed = 0f;
                for (var i = 0; i < pedestrianRoute.Length; i++)
                {
                    var a = pedestrianRoute[i];
                    var delta = pedestrianRoute[(i + 1) % pedestrianRoute.Length] - a;
                    var length = delta.magnitude;
                    var fraction = Mathf.Clamp01(Vector2.Dot(p - a, delta) / delta.sqrMagnitude);
                    var distance = (p - a - delta * fraction).sqrMagnitude;
                    if (distance < best) { best = distance; progress = traversed + length * fraction; }
                    traversed += length;
                }
                return progress;
            }
            var perimeter = 0f;
            for (var i = 0; i < pedestrianRoute.Length; i++)
                perimeter += Vector2.Distance(pedestrianRoute[i], pedestrianRoute[(i + 1) % pedestrianRoute.Length]);
            return Mathf.Repeat(Progress(to) - Progress(from), perimeter);
        }

        public void Configure(Vector2[] polygon)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Traffic zones must be saved before play.");
            dryBoundary = polygon == null ? throw new ArgumentNullException(nameof(polygon)) : (Vector2[])polygon.Clone();
            boundary = null;
            ResolveBoundary();
        }

        public ConvexArenaBoundary ResolveBoundary()
        {
            if (!string.Equals(gameObject.scene.path, CityMapSceneCatalog.GrandDistrictsScenePath, StringComparison.Ordinal))
                throw new InvalidOperationException("Fourth-map traffic zones cannot alter another arena.");
            if(Application.isPlaying && routeHalfWidth>0 && pedestrianRoute.Length>=2)
            {
                var body=GetComponent<RuntimeCollectibleBody>();
                InitializeRoute(body);
                var position=new Vector2(body.Body.position.x,body.Body.position.z);
                var nearby=-1;
                // The outgoing half of a rounded turn is still associated with
                // its corner waypoint. Keep the junction envelope until the
                // complete arc is behind the hull, otherwise the incoming
                // street boundary freezes a vehicle already on the outgoing leg.
                var junctionReach=vehicleRoute?Mathf.Max(24f,vehicleCornerRadius+12f):12f;
                for(var i=0;i<pedestrianRoute.Length;i++)
                    if((position-pedestrianRoute[i]).sqrMagnitude<junctionReach*junctionReach){nearby=i;break;}
                // Leaving the corner by centre distance can strand a diagonal
                // pedestrian hull outside both padded edges of the narrow lane.
                // Retain the existing junction envelope until the whole hull
                // fits the outgoing segment; its unchanged edges still prevent
                // the agent from travelling away from the junction off-route.
                if(!vehicleRoute && nearby<0 && junction>=0)
                {
                    var from=pedestrianRoute[(nextWaypoint+pedestrianRoute.Length-1)%pedestrianRoute.Length];
                    var to=pedestrianRoute[nextWaypoint];
                    var vertical=Mathf.Abs(to.y-from.y)>Mathf.Abs(to.x-from.x);
                    var centre=vertical?(from.x+to.x)*.5f:(from.y+to.y)*.5f;
                    var agent=GetComponent<LivingTraffic.LivingTrafficAgent>();
                    var hull=agent!=null?agent.FootprintCollider:null;
                    if(hull!=null)
                    {
                        var bounds=hull.bounds;
                        var minimum=vertical?bounds.min.x:bounds.min.z;
                        var maximum=vertical?bounds.max.x:bounds.max.z;
                        var inset=LivingTraffic.LivingTrafficProfile.BoundaryInsetPadding;
                        var outgoing=new Vector3(to.x-from.x,0f,to.y-from.y).normalized;
                        if(minimum<centre-routeHalfWidth+inset || maximum>centre+routeHalfWidth-inset ||
                            Vector3.Dot(agent.MotorForward,outgoing)<.98f)
                            nearby=junction;
                    }
                }
                if(segmentBoundary==null || boundaryWaypoint!=nextWaypoint || junction!=nearby)
                {
                    var a=pedestrianRoute[(nextWaypoint+pedestrianRoute.Length-1)%pedestrianRoute.Length];
                    var b=pedestrianRoute[nextWaypoint];
                    var vertical=Mathf.Abs(b.y-a.y)>Mathf.Abs(b.x-a.x);
                    var centre=vertical?(a.x+b.x)*.5f:(a.y+b.y)*.5f;
                    // All four lanes share the authored arterial deck envelope.
                    if(vehicleRoute)centre=Mathf.Sign(centre)*139.2f;
                    var width=vehicleRoute?vehicleDeckHalfWidth:routeHalfWidth;
                    var min=Vector2.Min(a,b);var max=Vector2.Max(a,b);
                    if(vertical){min.x=centre-width;max.x=centre+width;min.y-=14;max.y+=14;}
                    else{min.y=centre-width;max.y=centre+width;min.x-=14;max.x+=14;}
                    if(nearby>=0)
                    {
                        // The intersection contains both incident streets. Keep
                        // the incoming hull admissible while the route turns.
                        var corner=pedestrianRoute[nearby];
                        var half=vehicleRoute?Mathf.Max(35f,junctionReach+6f):15f;
                        min=corner-Vector2.one*half;max=corner+Vector2.one*half;
                    }
                    segmentBoundary=new ConvexArenaBoundary(new[]{new Float2(min.x,min.y),new Float2(max.x,min.y),new Float2(max.x,max.y),new Float2(min.x,max.y)});
                    boundaryWaypoint=nextWaypoint;
                    junction=nearby;
                }
                return segmentBoundary;
            }
            return boundary ??= new ConvexArenaBoundary(dryBoundary.Select(p => new Float2(p.x, p.y)).ToArray());
        }

        public void ConfigureRoute(Vector2[] waypoints,float halfWidth,bool vehicle)
        {
            if(!float.IsFinite(halfWidth)||halfWidth<=0)throw new ArgumentOutOfRangeException(nameof(halfWidth));
            ConfigurePedestrianRoute(waypoints);routeHalfWidth=halfWidth;vehicleRoute=vehicle;
        }

        public void ConfigurePedestrianRoute(Vector2[] waypoints)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Traffic routes must be saved before play.");
            ValidateRoute(waypoints);
            pedestrianRoute = (Vector2[])waypoints.Clone();
            ResetRoute();
        }

        public void ValidateSavedRoute()
        {
            ValidateRoute(pedestrianRoute);
        }

        private void ValidateRoute(Vector2[] waypoints)
        {
            if (waypoints == null || waypoints.Length < 2)
                throw new ArgumentException("A pedestrian route needs at least two saved waypoints.", nameof(waypoints));
            // Validate the complete saved route against its authored envelope;
            // the current segment is intentionally narrower during simulation.
            var dry = boundary ??= new ConvexArenaBoundary(dryBoundary.Select(p => new Float2(p.x,p.y)).ToArray());
            for (var i = 0; i < waypoints.Length; i++)
            {
                var point = waypoints[i];
                if (!float.IsFinite(point.x) || !float.IsFinite(point.y) ||
                    !dry.Contains(new Float2(point.x, point.y)))
                    throw new ArgumentException("Every waypoint must remain inside the dry movement zone.", nameof(waypoints));
                if ((point - waypoints[(i + 1) % waypoints.Length]).sqrMagnitude <= 2.5f * 2.5f)
                    throw new ArgumentException("Adjacent route waypoints need distinct arrival zones.", nameof(waypoints));
            }
        }

        public void ResetRoute()
        {
            routeGeneration = -1;
            nextWaypoint = 0;
            segmentBoundary=null;boundaryWaypoint=-1;junction=-1;
            roundedPath=null;
        }

        private void InitializeRoute(RuntimeCollectibleBody body)
        {
            if(routeGeneration==body.Generation)return;
            routeGeneration=body.Generation;nextWaypoint=0;boundaryWaypoint=-1;segmentBoundary=null;
            if(routeHalfWidth<=0)return;
            var p=new Vector2(body.Body.position.x,body.Body.position.z);var best=float.PositiveInfinity;
            for(var i=0;i<pedestrianRoute.Length;i++)
            {
                var a=pedestrianRoute[i];var b=pedestrianRoute[(i+1)%pedestrianRoute.Length];var d=b-a;
                var t=Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude);var distance=(p-(a+d*t)).sqrMagnitude;
                if(t>.999f)distance+=.01f;
                if(distance<best){best=distance;nextWaypoint=(i+1)%pedestrianRoute.Length;}
            }
        }

        public bool TryResolvePedestrianHeading(RuntimeCollectibleBody body, out Vector3 heading)
        {
            heading = Vector3.zero;
            if (pedestrianRoute.Length < 2) return false;
            if (body == null || body.gameObject != gameObject)
                throw new InvalidOperationException("A traffic route belongs to its saved body's root.");
            InitializeRoute(body);
            if(vehicleRoute && vehicleCornerRadius > 0)
                return TryResolveRoundedHeading(body, out heading);
            var position = body.Body.position;
            var target = pedestrianRoute[nextWaypoint];
            heading = new Vector3(target.x - position.x, 0f, target.y - position.z);
            var radius=Mathf.Max(Mathf.Abs(target.x),Mathf.Abs(target.y));
            var arrival=vehicleRoute?(radius>140f?12f:6f):2.5f;
            if (heading.sqrMagnitude <= arrival * arrival)
            {
                nextWaypoint = (nextWaypoint + 1) % pedestrianRoute.Length;
                target = pedestrianRoute[nextWaypoint];
                heading = new Vector3(target.x - position.x, 0f, target.y - position.z);
            }
            // Steer back toward the nearby lane centre after contact or a turn.
            // Aiming at a corner 300 m away retains lateral error for the whole
            // block and can strand the hull outside its next straight corridor.
            var previous=pedestrianRoute[(nextWaypoint+pedestrianRoute.Length-1)%pedestrianRoute.Length];
            var segment=target-previous;
            var length=segment.magnitude;
            var planar=new Vector2(position.x,position.z);
            var projected=Vector2.Dot(planar-previous,segment/length);
            var along=Mathf.Clamp(projected+arrival,0,length);
            var ahead=previous+segment*(along/length);
            // Finish lateral alignment inside the junction before asking the
            // motor to cross its outgoing edge. A diagonal look-ahead near
            // that edge can fail the boundary probe repeatedly and make a
            // pedestrian retreat instead of reaching the straight corridor.
            var onCentre=previous+segment*(Mathf.Clamp(projected,0,length)/length);
            if(!vehicleRoute && junction==(nextWaypoint+pedestrianRoute.Length-1)%pedestrianRoute.Length &&
                projected>6f && Vector2.Distance(planar,onCentre)>.15f)
                ahead=onCentre;
            heading=new Vector3(ahead.x-position.x,0,ahead.y-position.z);
            heading.Normalize();
            return heading.sqrMagnitude > .5f;
        }

        private bool TryResolveRoundedHeading(RuntimeCollectibleBody body, out Vector3 heading)
        {
            // Eight chords per quarter-circle retain the saved route's winding.
            // Only this optional fourth-map route mode uses rounded corners;
            // force, traction, collision response and physical yaw remain motor-owned.
            const int samplesPerCorner = 9;
            if(roundedPath == null)
            {
                roundedPath = new Vector2[pedestrianRoute.Length * samplesPerCorner];
                for(var i=0;i<pedestrianRoute.Length;i++)
                {
                    var corner=pedestrianRoute[i];
                    var incoming=corner-pedestrianRoute[(i+pedestrianRoute.Length-1)%pedestrianRoute.Length];
                    var outgoing=pedestrianRoute[(i+1)%pedestrianRoute.Length]-corner;
                    var radius=Mathf.Min(vehicleCornerRadius,Mathf.Min(incoming.magnitude,outgoing.magnitude)*.25f);
                    incoming.Normalize();outgoing.Normalize();
                    if(Mathf.Abs(Vector2.Dot(incoming,outgoing)) > .001f)
                        throw new InvalidOperationException("Rounded traffic routes require right-angle anchors.");
                    var centre=corner-incoming*radius+outgoing*radius;
                    for(var step=0;step<samplesPerCorner;step++)
                    {
                        var angle=step*Mathf.PI*.5f/(samplesPerCorner-1);
                        roundedPath[i*samplesPerCorner+step]=centre-outgoing*(radius*Mathf.Cos(angle))+incoming*(radius*Mathf.Sin(angle));
                    }
                }
            }
            var position=new Vector2(body.Body.position.x,body.Body.position.z);
            var best=float.PositiveInfinity;var segmentIndex=0;var fraction=0f;
            for(var i=0;i<roundedPath.Length;i++)
            {
                var delta=roundedPath[(i+1)%roundedPath.Length]-roundedPath[i];
                var t=Mathf.Clamp01(Vector2.Dot(position-roundedPath[i],delta)/delta.sqrMagnitude);
                var distance=(position-roundedPath[i]-delta*t).sqrMagnitude;
                if(distance<best){best=distance;segmentIndex=i;fraction=t;}
            }
            nextWaypoint=(segmentIndex/samplesPerCorner+(segmentIndex%samplesPerCorner==samplesPerCorner-1?1:0))%pedestrianRoute.Length;
            var target=Vector2.Lerp(roundedPath[segmentIndex],roundedPath[(segmentIndex+1)%roundedPath.Length],fraction);
            var lookAhead=Mathf.Clamp(3f+new Vector2(body.Body.linearVelocity.x,body.Body.linearVelocity.z).magnitude*.9f,4f,7f);
            for(var n=0;n<roundedPath.Length;n++)
            {
                var end=roundedPath[(segmentIndex+1)%roundedPath.Length];
                var distance=Vector2.Distance(target,end);
                if(distance>=lookAhead){target=Vector2.MoveTowards(target,end,lookAhead);break;}
                lookAhead-=distance;target=end;segmentIndex=(segmentIndex+1)%roundedPath.Length;
            }
            heading=new Vector3(target.x-position.x,0,target.y-position.y).normalized;
            // The existing vehicle motor interprets heading error as front-wheel
            // steering angle. Convert the pursuit point to bicycle curvature;
            // merely aiming at that point understeers a long-wheelbase bus.
            var agent=body.GetComponent<LivingTraffic.LivingTrafficAgent>();
            var forward=agent.MotionRig.WorldPlanarForward(body.Body.rotation);
            var alpha=Vector3.SignedAngle(forward,heading,Vector3.up)*Mathf.Deg2Rad;
            var distanceToTarget=Mathf.Max(.1f,Vector2.Distance(position,target));
            var steer=Mathf.Atan2(2f*agent.MotionRig.WheelbaseMetres*Mathf.Sin(alpha),distanceToTarget)*Mathf.Rad2Deg;
            heading=Quaternion.AngleAxis(steer,Vector3.up)*forward;
            return heading.sqrMagnitude>.5f;
        }
    }
}
