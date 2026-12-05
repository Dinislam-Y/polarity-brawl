#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest]
        public IEnumerator BothTracksWarnAtTheSharedStopLineAndRetainAnExistingWait()
        {
            var railway = Object.FindFirstObjectByType<GrandDistrictsRailway>();
            railway.enabled = false;
            foreach (var consist in railway.Consists)
            {
                foreach (var part in consist.parts)
                {
                    var position = consist.trackOrigin + consist.direction * (-140f - part.behindHead);
                    part.body.transform.SetPositionAndRotation(position, part.rotation);
                    part.body.Body.position = position;
                    part.body.Body.rotation = part.rotation;
                }
                Physics.SyncTransforms();
                var crossing = consist.direction * -139.2f + Vector3.up * .12f;
                var side = new Vector3(-consist.direction.z, 0, consist.direction.x);
                foreach (var sign in new[] { -1f, 1f })
                {
                    var approach = side * sign;
                    var label = consist.id + " approach=" + sign;
                    Assert.That(railway.IsRoadCrossingBlocked(crossing + approach * 28f, -approach, 12f), Is.True, label + " warning before either track");
                    Assert.That(railway.IsRoadCrossingBlocked(crossing + approach * 40f, -approach, 12f), Is.False, label + " distant road remains free");
                    Assert.That(railway.IsRoadCrossingBlocked(crossing + approach * 19.5f, -approach, 12f, true), Is.True, label + " braking cannot cancel itself");
                    Assert.That(railway.IsRoadCrossingBlocked(crossing + approach * 19.5f, -approach, 12f), Is.False, label + " previously admitted user must clear");
                    Assert.That(railway.IsRoadCrossingBlocked(crossing + approach * 28f, approach, 12f, true), Is.False, label + " outgoing user keeps moving");
                }
            }
            session.RestartSession();
            railway.enabled = true;
            yield return Fixed;
        }
    }
}
#endif
