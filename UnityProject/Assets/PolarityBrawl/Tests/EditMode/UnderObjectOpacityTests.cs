using NUnit.Framework;
using UnityEngine;
using PolarityBrawl.Runtime;

public sealed class UnderObjectOpacityTests
{
    private GameObject root;
    private BoxCollider shape;
    [SetUp] public void SetUp()
    {
        root = new GameObject("opacity footprint");
        root.transform.position = new Vector3(0, 2, 0);
        shape = root.AddComponent<BoxCollider>();
        shape.size = new Vector3(2, 4, 2);
        Physics.SyncTransforms();
    }
    [TearDown] public void TearDown() => Object.DestroyImmediate(root);
    [Test] public void BeneathObjectIsDetected() => Assert.IsTrue(UnderObjectOpacity.IsDirectlyAbove(shape, Vector3.zero));
    [Test] public void BesideObjectIsOpaque() => Assert.IsFalse(UnderObjectOpacity.IsDirectlyAbove(shape, new Vector3(1.1f, 0, 0)));
    [Test] public void AboveObjectIsNotUnderIt() => Assert.IsFalse(UnderObjectOpacity.IsDirectlyAbove(shape, new Vector3(0, 5, 0)));
    [Test] public void EmptyRotatedBoundsCornerIsNotUnderGeometry()
    {
        root.transform.rotation = Quaternion.Euler(0, 45, 0);
        Physics.SyncTransforms();
        Assert.IsFalse(UnderObjectOpacity.IsDirectlyAbove(shape, new Vector3(1.3f, 0, 1.3f)));
        Assert.IsTrue(UnderObjectOpacity.IsDirectlyAbove(shape, Vector3.zero));
    }
    [Test] public void DisabledAndTriggerShapesDoNotFade()
    {
        shape.enabled = false;
        Assert.IsFalse(UnderObjectOpacity.IsDirectlyAbove(shape, Vector3.zero));
        shape.enabled = true; shape.isTrigger = true;
        Assert.IsFalse(UnderObjectOpacity.IsDirectlyAbove(shape, Vector3.zero));
    }
}
