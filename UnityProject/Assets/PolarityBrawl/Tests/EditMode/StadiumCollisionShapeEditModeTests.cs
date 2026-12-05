using System;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.CityMaps;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
namespace PolarityBrawl.Tests.EditMode
{
    public sealed class StadiumCollisionShapeEditModeTests
    {
        [SetUp] public void OpenScene() => EditorSceneManager.OpenScene(CityMapSceneCatalog.GrandDistrictsScenePath);
        [TearDown] public void CloseScene() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        [Test] public void PitchIsPermanentGroundWithNoCaptureOrCollisionLid()
        {
            var ground = GameObject.Find("Stadium_Pitch_Ground");
            Assert.That(ground, Is.Not.Null);
            Assert.That(ground.GetComponentsInChildren<RuntimeCollectibleBody>(), Is.Empty);
            Assert.That(ground.GetComponentsInChildren<Rigidbody>(), Is.Empty);
            Assert.That(ground.GetComponentsInChildren<Collider>(), Is.Empty);
            Assert.That(ground.GetComponent<MeshFilter>().sharedMesh.triangles.Length, Is.GreaterThan(900));
            Assert.That(ground.GetComponent<MeshRenderer>().sharedMaterial.shader.name, Is.EqualTo("PolarityBrawl/Aperture Masked Lit"));
            var bodies = Object.FindFirstObjectByType<ArenaSceneBindings>().collectibleBodies;
            Assert.That(bodies.Any(b => b.StableInstanceId == "gd-00b78b03851c-00-section-07" || b.StableInstanceId == "gd-00b78b03851c-00-section-11"), Is.False);
        }
        [Test] public void ObjectsRetainGoalsButExcludeTerrainVerticesAndBroadFieldColliders()
        {
            var parts = Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsSortMode.None).Where(b => b.IsIndependentStadiumSection).ToArray();
            Assert.That(parts.Length, Is.EqualTo(14));
            foreach (var part in parts)
            {
                var mesh = part.GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices; var uv = mesh.uv; var indices = mesh.triangles;
                Assert.That(indices.Distinct().Count(), Is.EqualTo(vertices.Length), "Unused turf vertices would inflate capture geometry.");
                Assert.That(part.MapCaptureGeometry.TryGetEntry(mesh, out var entry), Is.True);
                CollectionAssert.AreEqual(vertices, entry.vertices); CollectionAssert.AreEqual(indices, entry.triangles);
                for (var i = 0; i < indices.Length; i += 3)
                {
                    var corners = new[] { indices[i], indices[i+1], indices[i+2] };
                    var sample = corners.Select(j => uv[j]).Aggregate(Vector2.zero, (a,b) => a+b)/3;
                    var height = corners.Max(j => part.transform.TransformPoint(vertices[j]).y);
                    Assert.That(sample.x > .625f && sample.y < .64f && height < .4f, Is.False, "Edible turf: " + part.StableInstanceId);
                }
            }
            foreach (var suffix in new[] { "06", "10" })
            {
                var goal = parts.Single(p => p.StableInstanceId.EndsWith("-"+suffix, StringComparison.Ordinal));
                Assert.That(goal.GetComponent<MeshFilter>().sharedMesh.bounds.size.x, Is.LessThan(4), "Goal retained the whole pitch width.");
                Assert.That(goal.GetComponents<Collider>().Length, Is.GreaterThan(0));
            }
        }
    }
}
