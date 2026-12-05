using System;
using NUnit.Framework;
using UnityEngine;
using PolarityBrawl.VisualMapAdminM1.Editor;

namespace PolarityBrawl.Tests.EditMode
{
    public sealed class VisualAdminM4WorkflowEditModeTests
    {
        [SetUp]
        public void SetUp()
        {
            MapEditorAdminM3State.ClearAll();
            MapEditorAdminM4State.ClearAll();
            MapEditorAdminM4Controller.ResetHistory();
            MapEditorAdminM4Controller.SyncHistorySource(null);
        }

        [TearDown]
        public void TearDown()
        {
            MapEditorAdminM4Controller.plan = null;
            MapEditorAdminM4Controller.bound = false;
            MapEditorAdminM4Controller.Unbind();
            MapEditorAdminM3State.ClearAll();
            MapEditorAdminM4State.ClearAll();
            foreach (var line in UnityEngine.Object.FindObjectsByType<LineRenderer>(FindObjectsSortMode.None))
                if (line != null && line.name.StartsWith("M4 ", StringComparison.Ordinal))
                    UnityEngine.Object.DestroyImmediate(line.gameObject);
        }

        [Test]
        public void M3WorkBlockReason_CleanState_AllowsSwitching()
        {
            Assert.IsNull(MapEditorAdminM4Controller.M3WorkBlockReason());
        }

        [Test]
        public void M3WorkBlockReason_DirtyDraft_BlocksWithM3Message()
        {
            MapEditorAdminM3State.SaveDraft(new MapAdminM3Plan { dirty = true });
            string reason = MapEditorAdminM4Controller.M3WorkBlockReason();
            Assert.IsNotNull(reason);
            StringAssert.Contains("M3", reason);
        }

        [Test]
        public void M3WorkBlockReason_PendingSave_Blocks()
        {
            MapEditorAdminM3State.SavePending(new MapAdminM3Plan());
            Assert.IsNotNull(MapEditorAdminM4Controller.M3WorkBlockReason());
        }

        [Test]
        public void MapActions_OpenIsWorkspaceFree_OthersRequireSource()
        {
            Assert.IsFalse(MapEditorAdminM4Controller.ActionNeedsWorkspace("OPEN"));
            Assert.IsTrue(MapEditorAdminM4Controller.ActionNeedsWorkspace("NEW_COPY"));
            Assert.IsTrue(MapEditorAdminM4Controller.ActionNeedsWorkspace("NEW_EMPTY"));
            Assert.IsTrue(MapEditorAdminM4Controller.ActionNeedsWorkspace("SAVE_BLOCK"));
        }

        [Test]
        public void Unbind_ResetsHistoryAndCursor()
        {
            SeedHistory();
            MapEditorAdminM4Controller.Unbind();
            Assert.AreEqual(0, MapEditorAdminM4Controller.History.Count);
            Assert.AreEqual(0, MapEditorAdminM4Controller.historyCursor);
            Assert.IsNull(MapEditorAdminM4Controller.historySourcePath);
        }

        [Test]
        public void SyncHistorySource_SameSource_KeepsUndoHistory()
        {
            MapEditorAdminM4Controller.SyncHistorySource("Assets/Maps/A.unity");
            SeedHistory();
            MapEditorAdminM4Controller.SyncHistorySource("Assets/Maps/A.unity");
            Assert.AreEqual(1, MapEditorAdminM4Controller.History.Count);
            Assert.AreEqual(1, MapEditorAdminM4Controller.historyCursor);
        }

        [Test]
        public void SyncHistorySource_DifferentSource_ResetsUndoHistory()
        {
            MapEditorAdminM4Controller.SyncHistorySource("Assets/Maps/A.unity");
            SeedHistory();
            MapEditorAdminM4Controller.SyncHistorySource("Assets/Maps/B.unity");
            Assert.AreEqual(0, MapEditorAdminM4Controller.History.Count);
            Assert.AreEqual(0, MapEditorAdminM4Controller.historyCursor);
            Assert.AreEqual("Assets/Maps/B.unity", MapEditorAdminM4Controller.historySourcePath);
        }

        [Test]
        public void BeginDraw_EntersNewRoadContext_ClearsSelectedRoad()
        {
            var plan = SeedRoadModePlan();
            plan.roads.Add(ExistingDraft("road-old", width: 4f));
            plan.selectedRoadToken = "road-old";

            MapEditorAdminM4Controller.BeginDraw();

            Assert.IsTrue(plan.drawing);
            Assert.IsNull(plan.selectedRoadToken);
            Assert.IsEmpty(plan.drawPoints);
        }

        [Test]
        public void BeginDraw_DirtySelectedRoad_StaysBlocked()
        {
            var plan = SeedRoadModePlan();
            plan.roads.Add(ExistingDraft("road-old", width: 4f));
            plan.selectedRoadToken = "road-old";
            plan.dirty = true;

            MapEditorAdminM4Controller.BeginDraw();

            Assert.IsFalse(plan.drawing);
            Assert.AreEqual("road-old", plan.selectedRoadToken);
        }

        [Test]
        public void DrawControls_WhileDrawing_EditDrawDefaults_NotSelectedRoad()
        {
            var plan = SeedRoadModePlan();
            var old = ExistingDraft("road-old", width: 4f);
            plan.roads.Add(old);
            plan.selectedRoadToken = "road-old";
            plan.drawing = true;
            plan.drawWidth = 6f;
            plan.drawTwoWay = true;
            plan.drawMajor = false;

            MapEditorAdminM4Controller.SetWidth("8.5");
            MapEditorAdminM4Controller.ToggleTwoWay();
            MapEditorAdminM4Controller.ToggleMajor();

            Assert.AreEqual(4f, old.width);
            Assert.IsTrue(old.twoWay);
            Assert.IsFalse(old.majorRoad);
            Assert.AreEqual(8.5f, plan.drawWidth);
            Assert.IsFalse(plan.drawTwoWay);
            Assert.IsTrue(plan.drawMajor);
            Assert.IsFalse(plan.dirty);
            Assert.AreEqual(0, MapEditorAdminM4Controller.History.Count);
        }

        [Test]
        public void SetWidth_WhileDrawing_InvalidInput_KeepsDrawWidth()
        {
            var plan = SeedRoadModePlan();
            plan.drawing = true;
            plan.drawWidth = 6f;

            MapEditorAdminM4Controller.SetWidth("0.1");
            Assert.AreEqual(6f, plan.drawWidth);
            MapEditorAdminM4Controller.SetWidth("abc");
            Assert.AreEqual(6f, plan.drawWidth);
            MapEditorAdminM4Controller.SetWidth("NaN");
            Assert.AreEqual(6f, plan.drawWidth);
        }

        [Test]
        public void SelectedRoadEdit_OutsideDrawing_StillMutatesSelectedRoad()
        {
            var plan = SeedRoadModePlan();
            var old = ExistingDraft("road-old", width: 4f);
            plan.roads.Add(old);
            plan.selectedRoadToken = "road-old";

            MapEditorAdminM4Controller.SetWidth("9.5");
            MapEditorAdminM4Controller.ToggleTwoWay();
            MapEditorAdminM4Controller.ToggleMajor();

            Assert.AreEqual(9.5f, old.width);
            Assert.IsFalse(old.twoWay);
            Assert.IsTrue(old.majorRoad);
            Assert.AreEqual(6f, plan.drawWidth);
            Assert.IsTrue(plan.drawTwoWay);
            Assert.IsFalse(plan.drawMajor);
            Assert.IsTrue(plan.dirty);
            Assert.AreEqual(3, MapEditorAdminM4Controller.History.Count);
        }

        [Test]
        public void FinishDraw_UsesLiveDrawDefaults_AsOneUndoUnit()
        {
            var plan = SeedRoadModePlan();
            plan.drawing = true;
            plan.drawPoints.Add(new Vector3(0, 0, 0));
            plan.drawPoints.Add(new Vector3(12, 0, 0));
            plan.drawWidth = 7.5f;
            plan.drawTwoWay = false;
            plan.drawMajor = true;

            MapEditorAdminM4Controller.FinishDraw();

            Assert.AreEqual(1, plan.roads.Count);
            var road = plan.roads[0];
            Assert.AreEqual(7.5f, road.width);
            Assert.IsFalse(road.twoWay);
            Assert.IsTrue(road.majorRoad);
            Assert.AreEqual(2, road.points.Length);
            Assert.AreEqual(road.token, plan.selectedRoadToken);
            Assert.IsFalse(plan.drawing);
            Assert.IsEmpty(plan.drawPoints);
            Assert.IsTrue(plan.dirty);
            Assert.AreEqual(1, MapEditorAdminM4Controller.History.Count);

            MapEditorAdminM4Controller.UndoRoad();
            Assert.AreEqual(0, MapEditorAdminM4Controller.historyCursor);
            Assert.AreEqual(0, MapEditorAdminM4Controller.plan.roads.Count);
        }

        [Test]
        public void CancelDraw_ClearsDraftPointsAndStopsDrawing()
        {
            var plan = SeedRoadModePlan();
            plan.drawing = true;
            plan.drawPoints.Add(new Vector3(0, 0, 0));
            plan.drawPoints.Add(new Vector3(5, 0, 0));

            MapEditorAdminM4Controller.CancelDraw();

            Assert.IsFalse(plan.drawing);
            Assert.IsEmpty(plan.drawPoints);
            Assert.AreEqual(0, plan.roads.Count);
            Assert.IsFalse(plan.dirty);
        }

        [Test]
        public void ResolveSourceIdentity_WorkshopContractWins()
        {
            var identity=MapEditorAdminM4Workspace.ResolveSourceIdentity(
                " workshop-map "," Workshop Name ","downtown","City Name",
                "Assets/Maps/Test.unity","guid-1");
            Assert.AreEqual("workshop-map",identity.MapId);
            Assert.AreEqual("Workshop Name",identity.DisplayName);
        }

        [Test]
        public void ResolveSourceIdentity_CityIdentityIsStableWithoutContract()
        {
            var identity=MapEditorAdminM4Workspace.ResolveSourceIdentity(
                null,null,"downtown","Центральные кварталы",
                "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity","guid-2");
            Assert.AreEqual("downtown",identity.MapId);
            Assert.AreEqual("Центральные кварталы",identity.DisplayName);
        }
        [Test]
        public void ResolveSourceIdentity_AssetGuidFallbackIsDeterministic()
        {
            var first=MapEditorAdminM4Workspace.ResolveSourceIdentity(
                null,null,null,null,"Assets/Maps/Fallback.unity","abc123");
            var second=MapEditorAdminM4Workspace.ResolveSourceIdentity(
                null,null,null,null,"Assets/Maps/Fallback.unity","abc123");
            Assert.AreEqual("scene-abc123",first.MapId);
            Assert.AreEqual(first.MapId,second.MapId);
            Assert.AreEqual("Fallback",first.DisplayName);
        }

        [Test]
        public void ResolveSourceIdentity_NoIdentityOrGuid_Throws()
        {
            Assert.Throws<InvalidOperationException>(()=>
                MapEditorAdminM4Workspace.ResolveSourceIdentity(
                    null,null,null,null,"Assets/Maps/Missing.unity",null));
        }

        static MapAdminM4Plan SeedRoadModePlan()
        {
            var plan = new MapAdminM4Plan { roadMode = true };
            MapEditorAdminM4Controller.plan = plan;
            MapEditorAdminM4Controller.bound = true;
            return plan;
        }

        static MapAdminM4RoadDraft ExistingDraft(string token, float width)
        {
            return new MapAdminM4RoadDraft
            {
                token = token,
                displayName = "Старая улица",
                points = Array.Empty<Vector3>(),
                width = width,
                twoWay = true
            };
        }

        static void SeedHistory()
        {
            MapEditorAdminM4Controller.History.Add(new MapEditorAdminM4Controller.HistoryEntry
            {
                label = "test",
                before = "{}",
                after = "{}"
            });
            MapEditorAdminM4Controller.historyCursor = MapEditorAdminM4Controller.History.Count;
        }
    }
}
