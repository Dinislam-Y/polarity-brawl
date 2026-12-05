#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEngine;
using UnityEngine.TestTools;

namespace PolarityBrawl.Tests.PlayMode
{
    public sealed partial class GrandDistrictsFullMapPlayModeTests
    {
        [UnityTest, Timeout(120000)]
        public IEnumerator TallForegroundTargetsStayInsideDepthRangeWithoutChangingFraming()
        {
            var view = session.GameplayCamera;
            view.GetComponent<ArenaFollowCamera>().enabled = false;
            var profile = view.GetComponent<CityMapCameraProfile>();
            view.transform.rotation = Quaternion.Euler(40,60,0);
            var forward = view.transform.forward;
            var groundForward = Vector3.ProjectOnPlane(forward,Vector3.up).normalized;
            var tower = session.CollectibleBodies.OrderByDescending(b=>b.WorldBounds.max.y).First();
            var roof = new Vector3(tower.WorldBounds.center.x,tower.WorldBounds.max.y,tower.WorldBounds.center.z);
            var target = new Vector3(roof.x,.12f,roof.z) + groundForward*55f;
            var folder = Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts/macos/tall-camera"));
            Directory.CreateDirectory(folder);
            foreach(var size in new[]{6.8f,28.535f,155.435f})
            {
                view.orthographicSize = size;
                var beforeDistance = Mathf.Max(43f,size*2);
                view.transform.position = target-forward*beforeDistance;
                var before = view.WorldToViewportPoint(roof);
                if(size==28.535f) Capture("before");
                var distance = profile.ResolveDistance(43f,size);
                profile.PreserveDepthClearance(target-forward*distance);
                var after = view.WorldToViewportPoint(roof);
                Assert.That(after.x,Is.EqualTo(before.x).Within(.0001f));
                Assert.That(after.y,Is.EqualTo(before.y).Within(.0001f));
                Assert.That(after.z,Is.GreaterThan(view.nearClipPlane));
                Assert.That(after.z,Is.LessThan(view.farClipPlane));
                if(size==28.535f)
                {
                    Assert.That(before.z,Is.LessThan(view.nearClipPlane),"Baseline must reproduce near-plane clipping.");
                    Assert.That(after.x,Is.InRange(0f,1f));
                    Assert.That(after.y,Is.InRange(0f,1f));
                    Capture("after");
                }
                Debug.Log($"TALL CAMERA size={size} baselineDepth={before.z} correctedDepth={after.z} distance={distance}");
            }
            yield return null;

            void Capture(string name)
            {
                var rt = new RenderTexture(1440,900,24);
                var previous = view.targetTexture;
                var active = RenderTexture.active;
                view.targetTexture=rt; view.Render(); RenderTexture.active=rt;
                var image = new Texture2D(1440,900,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,1440,900),0,0); image.Apply();
                File.WriteAllBytes(Path.Combine(folder,name+".png"),image.EncodeToPNG());
                view.targetTexture=previous;RenderTexture.active=active;
                Object.Destroy(image);Object.Destroy(rt);
            }
        }
    }
}
#endif
