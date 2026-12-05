#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(120000)]
        public IEnumerator UnsupportedTrainTipsFasterWithoutEarlyRelease()
        {
            var railway = Object.FindFirstObjectByType<GrandDistrictsRailway>();
            railway.enabled = false;
            var consist = railway.Consists[0];
            var b = consist.parts[0].body;
            var initial = b.Body.rotation;
            var initialHeight = b.Body.worldCenterOfMass.y;
            // An undersized hole under the COM must retain full floor support.
            session.SetApertureDiameterForValidation(1.9f);
            var com = b.Body.worldCenterOfMass;
            session.SetAperturePositionForValidation(new Vector2(com.x,com.z));
            for(var i=0;i<25;i++) yield return Fixed;
            Assert.That(b.Body.worldCenterOfMass.y,Is.EqualTo(initialHeight).Within(.04f));
            Assert.That(Quaternion.Angle(initial,b.Body.rotation),Is.LessThan(1f));
            while (session.DebugSizeLevel < 10) session.AdjustDebugSize(1);
            session.SetApertureDiameterForValidation(18f);
            // A fitting part on solid ground retains ordinary support.
            var away = com + consist.direction*20f;
            session.SetAperturePositionForValidation(new Vector2(away.x,away.z));
            for(var i=0;i<25;i++) yield return Fixed;
            Assert.That(b.Body.worldCenterOfMass.y,Is.EqualTo(initialHeight).Within(.04f));
            Assert.That(Quaternion.Angle(initial,b.Body.rotation),Is.LessThan(1f));
            var centre = b.Body.worldCenterOfMass + consist.direction * 5f;
            session.SetAperturePositionForValidation(new Vector2(centre.x, centre.z));
            for (var i=0;i<150;i++)
            {
                yield return Fixed;
                if (i==50) Assert.That(Quaternion.Angle(initial,b.Body.rotation),Is.GreaterThan(35f),"Faster tipping after support loss; previous response was about 26 degrees.");
                if (i%25==0) Debug.Log("TRAIN PROBE " + i + " sim=" + session.GameplaySimulationActive + " state=" + b.State + " tilt=" + Quaternion.Angle(initial,b.Body.rotation) + " bounds=" + b.WorldBounds + " velocity=" + b.Body.linearVelocity + " com=" + b.Body.worldCenterOfMass);
            }
            Assert.That(Quaternion.Angle(initial,b.Body.rotation), Is.GreaterThan(10f));
        }
    }
}
#endif
