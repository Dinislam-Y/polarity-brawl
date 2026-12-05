#if UNITY_EDITOR
using NUnit.Framework;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class WorkshopReleaseGuardEditModeTests
    {
        [Test]
        public void UrpAssetVersionMetadataDependencyIsAccepted()
        {
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "Packages/com.unity.render-pipelines.universal/Editor/AssetVersion.cs"), Is.False);
        }

        [Test]
        public void ProjectEditorDependencyStaysRejected()
        {
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "Assets/PolarityBrawl/Editor/Workshop/WorkshopReleaseGuard.cs"), Is.True);
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "Assets/Any/Editor/Tool.cs"), Is.True);
        }

        [Test]
        public void OtherPackageEditorDependencyStaysRejected()
        {
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "Packages/com.unity.render-pipelines.universal/Editor/OtherTool.cs"), Is.True);
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "Packages/com.example.package/Editor/Thing.cs"), Is.True);
        }

        [Test]
        public void UserSettingsDependencyStaysRejected()
        {
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "UserSettings/Layouts/default.dwlt"), Is.True);
        }

        [Test]
        public void RuntimeDependencyIsAccepted()
        {
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "Packages/com.unity.render-pipelines.universal/Runtime/Data/UniversalRenderPipelineAsset.cs"),
                Is.False);
            Assert.That(WorkshopReleaseGuard.IsRejectedDependency(
                "Assets/PolarityBrawl/Runtime/Gameplay/PolarityArenaSession.cs"), Is.False);
        }
    }
}
#endif
