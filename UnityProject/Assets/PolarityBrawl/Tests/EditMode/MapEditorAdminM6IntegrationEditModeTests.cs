using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.VisualMapAdminM1.Editor;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.Tests.EditMode
{
    /// <summary>
    /// M6A end-to-end coverage on real scenes and the real writer path
    /// (WorkshopSave/WorkshopDocument + WorkshopWriteLease). Complements the fake-port
    /// fault matrix with byte-level source/reopen truth.
    /// </summary>
    public sealed class MapEditorAdminM6IntegrationEditModeTests
    {
        string tempFolder;
        string receiptsRoot;
        Scene scene;

        [SetUp]
        public void SetUp()
        {
            MapEditorAdminM6Faults.Disarm();
            MapEditorAdminM1State.ClearAll();
            MapEditorAdminM3State.ClearAll();
            MapEditorAdminM4State.ClearAll();
            MapEditorAdminM5State.ClearAll();
            WorkshopJournal.Clear();
            WorkshopWriteLease.Release(WorkshopWriteLease.ActiveOwner);
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            tempFolder = "Assets/PolarityBrawl/Tests/TempM6_" + Guid.NewGuid().ToString("N");
            receiptsRoot = Path.Combine(Path.GetTempPath(), "m6a-it-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempFolder);
            AssetDatabase.Refresh();
        }

        [TearDown]
        public void TearDown()
        {
            MapEditorAdminM6Faults.Disarm();
            MapEditorAdminM1State.ClearAll();
            MapEditorAdminM3State.ClearAll();
            MapEditorAdminM4State.ClearAll();
            MapEditorAdminM5State.ClearAll();
            WorkshopJournal.Clear();
            WorkshopWriteLease.Release(WorkshopWriteLease.ActiveOwner);
            if (!string.IsNullOrEmpty(tempFolder)) AssetDatabase.DeleteAsset(tempFolder);
            if (Directory.Exists(receiptsRoot)) Directory.Delete(receiptsRoot, true);
        }

        WorkshopM6Ports RealPorts() => new()
        {
            Clock = new WorkshopM6UtcClock(),
            Receipts = new WorkshopM6FileReceipts(rootOverride: receiptsRoot),
            Lease = new WorkshopM6WriteLease(),
            Source = new WorkshopM6AssetStore(),
            Scenes = new WorkshopM6SceneAccess(),
            Faults = new MapEditorAdminM6Faults.Hook(),
            Reconciler = new MapEditorAdminM6Reconciler(),
            Executors =
            {
                [WorkshopM6SaveScope.Map] = new WorkshopM6MapExecutor(),
                [WorkshopM6SaveScope.Instance] = new WorkshopM6InstanceExecutor(),
                [WorkshopM6SaveScope.Prefab] = new WorkshopM6PrefabExecutor(),
                [WorkshopM6SaveScope.Profile] = new WorkshopM6ProfileExecutor()
            }
        };

        CollectibleDefinitionAsset NewDefinition(string id)
        {
            var def = ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();
            def.name = "def-" + id;
            def.stableId = "def-" + id;
            def.mass = 1f;
            def.value = 1;
            def.normalizedDimensions = Vector3.one;
            def.requiredCaptureDiameter = 1f;
            def.placementClearanceRadius = 0.1f;
            def.effectiveSize = 1f;
            AssetDatabase.CreateAsset(def, tempFolder + "/def-" + id + ".asset");
            return def;
        }

        GameObject NewBody(string name, string id, CollectibleDefinitionAsset definition = null)
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.name = name;
            SceneManager.MoveGameObjectToScene(root, scene);
            var rb = root.AddComponent<Rigidbody>();
            var collectible = root.AddComponent<CollectibleAuthoring>();
            collectible.definition = definition != null ? definition : NewDefinition(id);
            var body = root.AddComponent<RuntimeCollectibleBody>();
            var author = root.AddComponent<WorkshopObjectAuthoring>();
            author.authoringId = id + "-author";
            author.referenceWorldScale = Vector3.one;
            author.referenceDimensions = Vector3.one;
            author.referenceMass = 1f;
            author.mass = 1f;
            author.referenceValueHalfUnits = 1;
            author.valueHalfUnits = 1;
            author.dimensions = Vector3.one;
            var serialized = new SerializedObject(body);
            serialized.FindProperty("stableInstanceId").stringValue = id;
            serialized.FindProperty("body").objectReferenceValue = rb;
            serialized.FindProperty("collectible").objectReferenceValue = collectible;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        string SaveSource(string name = "Source")
        {
            string path = tempFolder + "/" + name + ".unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));
            return path;
        }

        static WorkshopM6Request TransformRequest(string opId, string path, string targetId,
            Vector3 position, WorkshopM6SaveScope scope)
        {
            string hash = WorkshopPaths.FileHash(path);
            return new WorkshopM6Request
            {
                operationId = opId,
                scope = scope,
                sourcePath = path,
                sourceHash = hash,
                targetId = targetId,
                targetIds = new List<string> { targetId },
                changes = new List<WorkshopM6ChangeEntry>
                {
                    new()
                    {
                        kind = WorkshopM6ChangeKind.SetInstanceTransform, targetId = targetId,
                        payloadJson = JsonUtility.ToJson(new WorkshopM6TransformPayload
                            { position = position })
                    }
                }
            };
        }

        [Test]
        public void InstanceScope_Transform_CompletesPersistsAndIsIdempotent()
        {
            NewBody("cube-a", "it-a");
            string path = SaveSource();
            var tx = new MapEditorAdminM6Transaction(RealPorts());
            var request = TransformRequest("it-move", path, "it-a", new Vector3(3, 0, -2),
                WorkshopM6SaveScope.Instance);

            var result = tx.Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            Assert.AreEqual(WorkshopM6Phase.Completed, result.phase);
            Assert.IsFalse(string.IsNullOrEmpty(result.requestFingerprint));
            Assert.IsFalse(string.IsNullOrEmpty(result.diffFingerprint));
            Assert.IsFalse(string.IsNullOrEmpty(result.savedHashAfter));
            Assert.AreNotEqual(result.sourceHashBefore, result.savedHashAfter);
            // The reopened scene already holds the saved position.
            var reopened = SceneManager.GetActiveScene();
            var moved = reopened.GetRootGameObjects().First(r => r.name == "cube-a");
            Assert.Less((moved.transform.position - new Vector3(3, 0, -2)).sqrMagnitude, 1e-6f);
            // Exact duplicate is idempotent; changed intent under the same operationId conflicts.
            var again = tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Completed, again.status);
            Assert.AreEqual(result.savedHashAfter, again.savedHashAfter);
            var conflict = tx.Submit(TransformRequest("it-move", path, "it-a",
                new Vector3(99, 0, 99), WorkshopM6SaveScope.Instance));
            Assert.AreEqual(WorkshopM6Status.Conflicted, conflict.status);
            Assert.AreEqual(WorkshopM6ErrorCode.OperationConflict, conflict.errorCode);
            Assert.Less((moved.transform.position - new Vector3(3, 0, -2)).sqrMagnitude, 1e-6f,
                "conflicting duplicate must not re-apply a different payload");
        }

        [Test]
        public void MapScope_TransformAndDelete_SavesWholeSource()
        {
            NewBody("cube-a", "map-a");
            NewBody("cube-b", "map-b");
            string path = SaveSource("MapSource");
            var tx = new MapEditorAdminM6Transaction(RealPorts());
            var request = TransformRequest("map-op", path, "map-a", new Vector3(1, 2, 3),
                WorkshopM6SaveScope.Map);
            request.changes.Add(new WorkshopM6ChangeEntry
                { kind = WorkshopM6ChangeKind.DeleteObjects, targetId = "map-b", deleted = true });
            request.targetIds = new List<string> { "map-b" };

            var result = tx.Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            Assert.IsNull(roots.FirstOrDefault(r => r.name == "cube-b"), "deleted body persisted");
            var moved = roots.FirstOrDefault(r => r.name == "cube-a");
            Assert.IsNotNull(moved);
            Assert.Less((moved.transform.position - new Vector3(1, 2, 3)).sqrMagnitude, 1e-6f);
            Assert.IsTrue(result.idMap.Any(m => m.kind == "deleted" && m.localId == "map-b"));
        }

        [Test]
        public void ProfileScope_FirstOverride_WritesSharedAssetAndLeavesSceneClean()
        {
            var definition = NewDefinition("profile-a");
            var root = NewBody("profile-body", "profile-a", definition);
            var authoring = root.GetComponent<WorkshopObjectAuthoring>();
            authoring.hasBalanceOverride = false;
            string path = SaveSource("ProfileSource");
            string definitionPath = AssetDatabase.GetAssetPath(definition);
            string sceneHashBefore = WorkshopPaths.FileHash(path);
            string definitionHashBefore = WorkshopPaths.FileHash(definitionPath);
            var request = new WorkshopM6Request
            {
                operationId = "profile-first-override",
                scope = WorkshopM6SaveScope.Profile,
                sourcePath = path,
                sourceHash = sceneHashBefore,
                targetId = "profile-a",
                targetIds = new List<string> { "profile-a" },
                dependencies = new List<WorkshopSourceStamp>
                {
                    new() { path = definitionPath, hash = definitionHashBefore }
                },
                changes = new List<WorkshopM6ChangeEntry>
                {
                    new()
                    {
                        kind = WorkshopM6ChangeKind.SetProfile,
                        targetId = "profile-a",
                        payloadJson = JsonUtility.ToJson(new WorkshopM6ProfilePayload
                            { mass = 4.25f, valueHalfUnits = 9 })
                    }
                }
            };

            var result = new MapEditorAdminM6Transaction(RealPorts()).Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            Assert.AreEqual(sceneHashBefore, WorkshopPaths.FileHash(path),
                "Profile scope must not write scene bytes.");
            Assert.AreEqual(sceneHashBefore, result.sourceHashAfter);
            Assert.AreNotEqual(definitionHashBefore, result.savedHashAfter);
            var saved = AssetDatabase.LoadAssetAtPath<CollectibleDefinitionAsset>(definitionPath);
            Assert.IsNotNull(saved);
            Assert.AreEqual(4.25f, saved.mass, 1e-4f);
            Assert.AreEqual(9, saved.value);
            Assert.IsTrue(saved.workshopUseDefinitionBalance);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty,
                "Profile staging changes must not remain as an unsaved map edit.");
            var reopenedAuthoring = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(x => x.GetComponentsInChildren<WorkshopObjectAuthoring>(true))
                .Single(x => x.authoringId == "profile-a-author");
            Assert.IsFalse(reopenedAuthoring.hasBalanceOverride,
                "The unchanged scene must reopen from its saved bytes.");
        }

        [Test]
        public void PrefabScope_WritesPrefabAndLeavesSourceSceneClean()
        {
            var template = NewBody("prefab-template", "prefab-template");
            string prefabPath = tempFolder + "/PrefabBody.prefab";
            Assert.IsNotNull(PrefabUtility.SaveAsPrefabAsset(template, prefabPath));
            UnityEngine.Object.DestroyImmediate(template);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            WorkshopObjects.NewIds(root);
            string targetId = root.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
            var instanceAuthoring = root.GetComponent<WorkshopObjectAuthoring>();
            string instanceAuthoringId = instanceAuthoring.authoringId;
            Assert.IsFalse(string.IsNullOrEmpty(targetId));
            Assert.IsFalse(string.IsNullOrEmpty(instanceAuthoringId));
            using (var identity = new SerializedObject(instanceAuthoring))
            {
                identity.Update();
                Assert.IsTrue(identity.FindProperty("authoringId").prefabOverride,
                    "NewIds must persist the scene-instance authoringId as a prefab override");
            }
            AssetDatabase.SaveAssets();
            string path = SaveSource("PrefabSource");
            string sceneHashBefore = WorkshopPaths.FileHash(path);
            string prefabHashBefore = WorkshopPaths.FileHash(prefabPath);
            var physics = WorkshopObjects.DescribePhysics(root);
            physics.mass = 3.5f;
            var request = new WorkshopM6Request
            {
                operationId = "prefab-physics",
                scope = WorkshopM6SaveScope.Prefab,
                sourcePath = path,
                sourceHash = sceneHashBefore,
                targetId = targetId,
                targetIds = new List<string> { targetId },
                dependencies = new List<WorkshopSourceStamp>
                {
                    new() { path = prefabPath, hash = prefabHashBefore }
                },
                changes = new List<WorkshopM6ChangeEntry>
                {
                    new()
                    {
                        kind = WorkshopM6ChangeKind.SetPhysics,
                        targetId = targetId,
                        payloadJson = JsonUtility.ToJson(new WorkshopM6PhysicsPayload
                            { physics = physics })
                    },
                    new()
                    {
                        kind = WorkshopM6ChangeKind.SavePrefabSource,
                        targetPath = prefabPath
                    }
                }
            };

            var result = new MapEditorAdminM6Transaction(RealPorts()).Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            Assert.AreEqual(sceneHashBefore, WorkshopPaths.FileHash(path),
                "Prefab scope must not write scene bytes.");
            Assert.AreEqual(sceneHashBefore, result.sourceHashAfter);
            Assert.AreNotEqual(prefabHashBefore, result.savedHashAfter);
            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                Assert.AreEqual(3.5f, contents.GetComponent<Rigidbody>().mass, 1e-4f);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty,
                "Prefab staging changes must not remain as an unsaved map edit.");
            var reopenedBody = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(x => x.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .Single(x => x.StableInstanceId == targetId);
            Assert.IsNotNull(reopenedBody,
                "The scene instance must retain its own stable identity after prefab reimport.");
            var reopenedAuthoring = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(x => x.GetComponentsInChildren<WorkshopObjectAuthoring>(true))
                .Single(x => x.authoringId == instanceAuthoringId);
            Assert.IsNotNull(reopenedAuthoring,
                "The scene instance must retain its authoring identity after prefab reimport.");
        }

        [Test]
        public void PrefabScope_InheritedAuthoringIdentity_IsRejectedBeforeMutation()
        {
            var template = NewBody("prefab-inherited-template", "prefab-inherited");
            string prefabPath = tempFolder + "/PrefabInherited.prefab";
            Assert.IsNotNull(PrefabUtility.SaveAsPrefabAsset(template, prefabPath));
            UnityEngine.Object.DestroyImmediate(template);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            string targetId = root.GetComponent<RuntimeCollectibleBody>().StableInstanceId;
            Assert.IsFalse(string.IsNullOrEmpty(
                root.GetComponent<WorkshopObjectAuthoring>().authoringId),
                "fixture must inherit a non-empty authoringId from the prefab");
            AssetDatabase.SaveAssets();
            string path = SaveSource("PrefabInheritedSource");
            string sceneHashBefore = WorkshopPaths.FileHash(path);
            string prefabHashBefore = WorkshopPaths.FileHash(prefabPath);
            var physics = WorkshopObjects.DescribePhysics(root);
            physics.mass = 6.5f;
            var request = new WorkshopM6Request
            {
                operationId = "prefab-inherited-id-rejected",
                scope = WorkshopM6SaveScope.Prefab,
                sourcePath = path,
                sourceHash = sceneHashBefore,
                targetId = targetId,
                targetIds = new List<string> { targetId },
                dependencies = new List<WorkshopSourceStamp>
                {
                    new() { path = prefabPath, hash = prefabHashBefore }
                },
                changes = new List<WorkshopM6ChangeEntry>
                {
                    new()
                    {
                        kind = WorkshopM6ChangeKind.SetPhysics,
                        targetId = targetId,
                        payloadJson = JsonUtility.ToJson(new WorkshopM6PhysicsPayload
                            { physics = physics })
                    },
                    new()
                    {
                        kind = WorkshopM6ChangeKind.SavePrefabSource,
                        targetPath = prefabPath
                    }
                }
            };

            var result = new MapEditorAdminM6Transaction(RealPorts()).Submit(request);

            Assert.AreEqual(WorkshopM6Status.Rejected, result.status, result.message);
            Assert.AreEqual(WorkshopM6ErrorCode.UnsupportedScope, result.errorCode);
            Assert.AreEqual(WorkshopM6ScopeVerdict.RejectedUnsupportedSource, result.verdict);
            Assert.AreEqual(sceneHashBefore, WorkshopPaths.FileHash(path));
            Assert.AreEqual(prefabHashBefore, WorkshopPaths.FileHash(prefabPath));
        }

        [Test]
        public void Conflict_SourceHashDrift_NeverTouchesBytes()
        {
            NewBody("cube-a", "conf-a");
            string path = SaveSource();
            string before = File.ReadAllText(path);
            var request = TransformRequest("conflict", path, "conf-a", Vector3.one,
                WorkshopM6SaveScope.Instance);
            // External write between drafting and submit.
            File.AppendAllText(path, "\n# external");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var result = new MapEditorAdminM6Transaction(RealPorts()).Submit(request);

            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.SourceConflict, result.errorCode);
            Assert.AreEqual(before + "\n# external", File.ReadAllText(path),
                "conflict must not overwrite the externally changed source");
        }

        [Test]
        public void Lease_OtherWriter_ProducesConflict()
        {
            NewBody("cube-a", "lease-a");
            string path = SaveSource();
            Assert.IsTrue(WorkshopWriteLease.Claim("other-owner", path, out _));
            var request = TransformRequest("lease-op", path, "lease-a", Vector3.one,
                WorkshopM6SaveScope.Instance);

            var result = new MapEditorAdminM6Transaction(RealPorts()).Submit(request);

            Assert.AreEqual(WorkshopM6Status.Conflicted, result.status);
            Assert.AreEqual(WorkshopM6ErrorCode.WriterLeaseLost, result.errorCode);
            WorkshopWriteLease.Release("other-owner");
        }

        [Test]
        public void Fault_AfterSaveBeforeReopen_ResumeVerifiesWithoutReapply()
        {
            NewBody("cube-a", "post-save");
            string path = SaveSource();
            var ports = RealPorts();
            var tx = new MapEditorAdminM6Transaction(ports);
            var request = TransformRequest("post-save", path, "post-save", new Vector3(5, 0, 5),
                WorkshopM6SaveScope.Instance);

            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.AfterSaveBeforeReopen);
            var interrupted = tx.Submit(request);
            Assert.AreEqual(WorkshopM6Status.Running, interrupted.status);
            MapEditorAdminM6Faults.Disarm();
            // Simulate a schema-v1 SourceSaved receipt created before sourceHashAfter existed.
            var store = (WorkshopM6FileReceipts)ports.Receipts;
            var legacyReceipt = store.Load(request.operationId);
            legacyReceipt.sourceHashAfter = "";
            store.Save(legacyReceipt);

            var resumed = new MapEditorAdminM6Transaction(ports).Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Completed, resumed.status, resumed.message);
            string expectedHash = WorkshopPaths.FileHash(path);
            var persisted = store.Load(request.operationId);
            Assert.AreEqual(expectedHash, persisted.sourceHashAfter,
                "Resume must persist the reconstructed source hash in the durable receipt.");
            Assert.AreEqual(persisted.sourceHashAfter, resumed.sourceHashAfter,
                "Result projection must expose the durable source hash.");
            var moved = SceneManager.GetActiveScene().GetRootGameObjects()
                .First(r => r.name == "cube-a");
            Assert.Less((moved.transform.position - new Vector3(5, 0, 5)).sqrMagnitude, 1e-6f,
                "resume must verify the committed save, not re-apply");
        }

        [Test]
        public void MissingTarget_IsRejectedBeforeAnyMutation()
        {
            NewBody("cube-a", "rb-a");
            string path = SaveSource();
            string originalHash = WorkshopPaths.FileHash(path);
            var request = TransformRequest("rollback", path, "rb-a", Vector3.one,
                WorkshopM6SaveScope.Instance);
            // Validation must catch the nonexistent target before any live mutation —
            // that is exactly what prevents partial applies in the real pipeline.
            request.changes.Add(new WorkshopM6ChangeEntry
                { kind = WorkshopM6ChangeKind.DeleteObjects, targetId = "missing-target", deleted = true });

            var result = new MapEditorAdminM6Transaction(RealPorts()).Submit(request);

            Assert.AreEqual(WorkshopM6Status.Rejected, result.status, result.message);
            Assert.AreEqual(originalHash, WorkshopPaths.FileHash(path),
                "rejected request must leave source bytes identical");
        }

        [Test]
        public void Fault_DuringApply_RequiresReloadThenResumesWithoutLoss()
        {
            NewBody("mid-apply-a", "mid-a");
            string path = SaveSource("MidApply");
            string sourceHash = WorkshopPaths.FileHash(path);
            var ports = RealPorts();
            var tx = new MapEditorAdminM6Transaction(ports);
            var request = TransformRequest("mid-apply", path, "mid-a",
                new Vector3(4, 0, -1), WorkshopM6SaveScope.Instance);
            MapEditorAdminM6Faults.Arm(WorkshopM6FaultPoint.DuringApply);
            var interrupted = tx.Submit(request);
            MapEditorAdminM6Faults.Disarm();
            Assert.AreEqual(WorkshopM6Status.Running, interrupted.status);
            Assert.IsTrue(SceneManager.GetActiveScene().isDirty);
            Assert.AreEqual(sourceHash, WorkshopPaths.FileHash(path));

            var blocked = tx.Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Running, blocked.status);
            Assert.AreEqual(WorkshopM6ErrorCode.RecoveryRequired, blocked.errorCode);
            Assert.AreEqual(1, tx.Pending().Count);

            var reloaded = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
            {
                operationId = "reload-mid-apply",
                command = WorkshopM6ServiceCommand.ReloadSource,
                scenePath = path
            }, new WorkshopM6FileReceipts(rootOverride: receiptsRoot));
            Assert.AreEqual(WorkshopM6Status.Completed, reloaded.status, reloaded.message);
            var completed = tx.Resume(request.operationId);
            Assert.AreEqual(WorkshopM6Status.Completed, completed.status, completed.message);
            var bodies = SceneManager.GetActiveScene().GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<RuntimeCollectibleBody>(true))
                .Where(b => b.StableInstanceId == "mid-a").ToArray();
            Assert.AreEqual(1, bodies.Length);
            Assert.Less((bodies[0].transform.position - new Vector3(4, 0, -1)).sqrMagnitude, 1e-6f);
            Assert.AreEqual(0, tx.Pending().Count);
        }

        [Test]
        public void Reconciler_MarksReceiptOnce()
        {
            var reconciler = new MapEditorAdminM6Reconciler();
            var receipt = new WorkshopM6Receipt
            {
                operationId = "rec-1", terminal = true, status = WorkshopM6Status.Completed,
                sourcePath = "Assets/x.unity", savedHashAfter = "h"
            };
            reconciler.Reconcile(receipt);
            Assert.IsTrue(receipt.reconciled);
            Assert.DoesNotThrow(() => reconciler.Reconcile(receipt));
        }

        [Test]
        public void Recovery_ProducesSeparateCopy_AndNeverDuplicates()
        {
            NewBody("cube-a", "rec-a");
            string path = SaveSource("RecoverSource");
            byte[] bytes = File.ReadAllBytes(path);
            var draft = new WorkshopDraft
            {
                schemaVersion = 2,
                sourcePath = path,
                sourceHash = WorkshopPaths.FileHash(path),
                sceneText = Convert.ToBase64String(bytes),
                sceneEncoding = "base64",
                sceneHash = WorkshopPaths.HashBytes(bytes),
                createdUtc = DateTime.UtcNow.ToString("O"),
                journal = new List<string> { "recovery-marker" }
            };
            WorkshopDocument.WriteDraft(draft);
            try
            {
                var receipts = new WorkshopM6FileReceipts(rootOverride: receiptsRoot);
                var unsafeName = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                {
                    operationId = "recover-unsafe",
                    command = WorkshopM6ServiceCommand.Recover,
                    recoveredName = "../Escape"
                }, receipts);
                Assert.AreEqual(WorkshopM6Status.Failed, unsafeName.status);
                Assert.AreEqual(WorkshopM6ErrorCode.InvalidPath, unsafeName.errorCode);
                var first = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                    { operationId = "recover-1", command = WorkshopM6ServiceCommand.Recover }, receipts);
                Assert.AreEqual(WorkshopM6Status.Completed, first.status, first.message);
                Assert.IsTrue(File.Exists(first.recoveredPath),
                    "recoveredPath=" + (first.recoveredPath ?? "<null>") +
                    " dir=" + string.Join(";", Directory.GetFiles(tempFolder)));
                Assert.AreNotEqual(path, first.recoveredPath);
                Assert.IsFalse(first.undoRestored, "Unity Undo restore is impossible — must stay false");
                Assert.AreEqual(WorkshopPaths.FileHash(path), draft.sourceHash,
                    "source must remain byte-identical");
                WorkshopJournal.Clear(); // simulate an editor/domain restart before the retry
                var second = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                    { operationId = "recover-2", command = WorkshopM6ServiceCommand.Recover }, receipts);
                Assert.AreEqual(WorkshopM6Status.Completed, second.status, second.message);
                Assert.AreEqual(first.recoveredPath, second.recoveredPath,
                    "repeated recovery of the same draft must reuse the copy, not duplicate it");
                CollectionAssert.Contains(WorkshopJournal.Operations, "recovery-marker",
                    "reopening the idempotent copy must also restore the draft journal");

                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                string external = File.ReadAllText(first.recoveredPath) + "\n# external-recovery-edit";
                File.WriteAllText(first.recoveredPath, external);
                AssetDatabase.ImportAsset(first.recoveredPath, ImportAssetOptions.ForceUpdate);
                var conflict = MapEditorAdminM6Recovery.Dispatch(new WorkshopM6ServiceRequest
                    { operationId = "recover-3", command = WorkshopM6ServiceCommand.Recover }, receipts);
                Assert.AreEqual(WorkshopM6Status.Conflicted, conflict.status, conflict.message);
                Assert.AreEqual(WorkshopM6ErrorCode.SourceConflict, conflict.errorCode);
                Assert.AreEqual(external, File.ReadAllText(first.recoveredPath),
                    "Recovery must never overwrite an externally changed recovered copy.");
            }
            finally
            {
                if (File.Exists(WorkshopDocument.DraftPath)) File.Delete(WorkshopDocument.DraftPath);
            }
        }

        [Test]
        public void MapSettings_CustomCameraFalse_PersistsOnProductionSceneCopy()
        {
            const string productionScene =
                "Assets/PolarityBrawl/Scenes/PolarityArena_RC.unity";
            string path = tempFolder + "/CameraReset.unity";
            Assert.IsTrue(AssetDatabase.CopyAsset(productionScene, path));
            AssetDatabase.ImportAsset(path,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            var session = WorkshopWorld.InScene<PolarityArenaSession>(scene).Single();
            var camera = WorkshopWorld.InScene<ArenaFollowCamera>(scene).Single();
            WorkshopMapSettings.SetCamera(camera, true, 22f,
                new Vector3(55f, 35f, 0f), new Vector3(-12f, 25f, -7f), .7f);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            WorkshopDocument.AcceptSavedSource(path);
            WorkshopJournal.Clear();

            var request = new WorkshopM6Request
            {
                operationId = "camera-reset-production-copy",
                scope = WorkshopM6SaveScope.Map,
                sourcePath = path,
                sourceHash = WorkshopPaths.FileHash(path),
                targetId = "map",
                changes = new List<WorkshopM6ChangeEntry>
                {
                    new()
                    {
                        kind = WorkshopM6ChangeKind.SetMapSettings,
                        targetId = "map",
                        payloadJson = JsonUtility.ToJson(new WorkshopM6MapPayload
                        {
                            spawn = session.SpawnXZ,
                            customCamera = false,
                            cameraSize = 15f,
                            cameraAngles = new Vector3(40f, 60f, 0f),
                            cameraOffset = new Vector3(-30f, 29.862f, -18f),
                            cameraDamping = .2f
                        })
                    }
                }
            };

            var result = new MapEditorAdminM6Transaction(RealPorts()).Submit(request);

            Assert.AreEqual(WorkshopM6Status.Completed, result.status, result.message);
            var reopenedCamera = WorkshopWorld.InScene<ArenaFollowCamera>(
                SceneManager.GetActiveScene()).Single();
            var serialized = new SerializedObject(reopenedCamera);
            Assert.IsFalse(serialized.FindProperty("workshopCustomFraming").boolValue);
            Assert.AreEqual(15f, reopenedCamera.LandscapeOrthographicSize, 1e-4f);
            Assert.AreEqual(17.5f, reopenedCamera.PortraitOrthographicSize, 1e-4f);
            Assert.Less((reopenedCamera.FixedEulerAngles -
                         new Vector3(40f, 60f, 0f)).sqrMagnitude, 1e-6f);
            Assert.Less((reopenedCamera.LandscapeRelativeOffset -
                         new Vector3(-30f, 29.862f, -18f)).sqrMagnitude, 1e-6f);
            Assert.Less((reopenedCamera.PortraitRelativeOffset -
                         new Vector3(-30f, 29.862f, -18f)).sqrMagnitude, 1e-6f);
            Assert.AreEqual(.2f, reopenedCamera.DampingSeconds, 1e-4f);
        }

        [Test]
        public void ScopeAvailability_AllowsBorrowedVisualWriterForSameSource()
        {
            NewBody("scope-a", "scope-a");
            string path = SaveSource("ScopeLease");
            Assert.IsTrue(WorkshopWriteLease.Claim(MapEditorAdminM1Controller.WriterOwner,
                path, out var reason), reason);
            try
            {
                var request = TransformRequest("scope-borrowed", path, "scope-a",
                    Vector3.one, WorkshopM6SaveScope.Instance);
                var verdict = MapEditorAdminM6Scopes.Check(request, out var scopeReason);
                Assert.AreEqual(WorkshopM6ScopeVerdict.Allowed, verdict, scopeReason);
                Assert.AreEqual(MapEditorAdminM1Controller.WriterOwner,
                    WorkshopWriteLease.ActiveOwner);
                Assert.AreEqual(path, WorkshopWriteLease.ActiveScenePath);
            }
            finally
            {
                WorkshopWriteLease.Release(MapEditorAdminM1Controller.WriterOwner);
            }
        }

        [Test]
        public void Reconciler_UsesSceneHashAndDoesNotConsumeAnotherM1Source()
        {
            MapEditorAdminM1State.SavePending(new MapAdminPendingCommit
            {
                operationId = "foreign-m1",
                scenePath = "Assets/Other.unity",
                targetId = "other"
            });
            MapEditorAdminM3State.SavePending(new MapAdminM3Plan
            {
                operationId = "m3-op",
                scenePath = "Assets/Current.unity",
                sourceHash = "old-scene-hash",
                selectedIds = new List<string> { "draft-a" },
                drafts = new List<MapAdminM3DraftItem>
                {
                    new() { draftId = "draft-a", sourceId = "source-a" }
                }
            });
            var receipt = new WorkshopM6Receipt
            {
                operationId = "reconcile-hashes",
                receiptKind = WorkshopM6ReceiptKind.SaveTransaction,
                terminal = true,
                status = WorkshopM6Status.Completed,
                sourcePath = "Assets/Current.unity",
                sourceHashBefore = "old-scene-hash",
                sourceHashAfter = "new-scene-hash",
                savedHashAfter = "prefab-or-profile-hash",
                idMap = new List<WorkshopM6IdMapping>
                {
                    new() { localId = "draft-a", savedId = "saved-a", kind = "draft" }
                }
            };

            new MapEditorAdminM6Reconciler().Reconcile(receipt);

            Assert.IsTrue(receipt.reconciled);
            Assert.IsNotNull(MapEditorAdminM1State.LoadPending(),
                "an unrelated M1 pending request must survive reconciliation");
            Assert.AreEqual("foreign-m1", MapEditorAdminM1State.LoadPending().operationId);
            var result = MapEditorAdminM3State.LoadResult();
            Assert.IsNotNull(result);
            Assert.AreEqual("new-scene-hash", result.savedHash,
                "M3 tracks the source scene hash, not the written prefab/profile hash");
            Assert.AreEqual(1, result.created.Count);
            Assert.AreEqual("saved-a", result.created[0].savedId);
            Assert.IsNull(MapEditorAdminM3State.LoadPending());
            Assert.IsNull(MapEditorAdminM3State.LoadDraft());
        }

        [Test]
        public void TwentyCycles_RealSaves_Stable()
        {
            NewBody("cube-a", "cycle-a");
            string path = SaveSource("Cycle");
            var tx = new MapEditorAdminM6Transaction(RealPorts());
            for (int i = 0; i < 20; i++)
            {
                var result = tx.Submit(TransformRequest("cycle-" + i, path, "cycle-a",
                    new Vector3(i + 1, 0, 0), WorkshopM6SaveScope.Instance));
                Assert.AreEqual(WorkshopM6Status.Completed, result.status, "cycle " + i);
            }
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            Assert.AreEqual(1, roots.Count(r => r.name == "cube-a"), "no duplicate objects after 20 saves");
            Assert.AreEqual(0, tx.Pending().Count);
        }
    }
}
