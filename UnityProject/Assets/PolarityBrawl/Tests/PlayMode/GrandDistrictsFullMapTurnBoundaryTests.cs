#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime.CityMaps;
using PolarityBrawl.Runtime.LivingTraffic;
using UnityEngine;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;
namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(60000)]
        public IEnumerator VehicleLeavesRoundedCornerThroughOutgoingStreetBoundary()
        {
            var agents=Object.FindObjectsByType<LivingTrafficAgent>(FindObjectsSortMode.None);
            var car=agents.Single(a=>a.StableInstanceId=="gd-1f930a93ff39-00");
            foreach(var other in agents)if(other!=car)other.gameObject.SetActive(false);
            var previousScale=Time.timeScale;
            try
            {
                session.SetPlatformSuspended(false);
                Time.timeScale=3;
                // Actual outgoing portion of the saved north-east turn, where
                // the old 24m envelope switched back to the incoming street.
                var forward=car.MotionRig.WorldPlanarForward(Quaternion.identity);
                var rotation=Quaternion.LookRotation(Vector3.left)*Quaternion.Inverse(Quaternion.LookRotation(forward));
                var position=new Vector3(124,car.Body.position.y,141.45f);
                car.transform.SetPositionAndRotation(position,rotation);
                car.Body.position=position;car.Body.rotation=rotation;
                car.Body.linearVelocity=Vector3.zero;car.Body.angularVelocity=Vector3.zero;
                car.GetComponent<GrandDistrictsTrafficZone>().ResetRoute();
                Physics.SyncTransforms();
                var start=Time.fixedTime;
                while(car.Body.position.x>105 && Time.fixedTime-start<20)yield return Fixed;
                Assert.That(car.Body.position.x,Is.LessThanOrEqualTo(105),"Physical drive must leave the corner instead of freezing at x≈117.4.");
                Assert.That(car.CollectibleBody.State,Is.EqualTo(CaptureLifecycleState.Grounded));
            }
            finally{Time.timeScale=previousScale;}
        }
    }
}
#endif
