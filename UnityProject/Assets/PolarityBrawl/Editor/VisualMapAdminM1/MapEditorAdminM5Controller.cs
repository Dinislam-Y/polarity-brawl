using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.Workshop;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM5Controller
    {
        internal sealed class HistoryEntry
        {
            public string label;
            public string before;
            public string after;
        }

        internal struct BoneBaseline
        {
            public Transform bone;
            public Vector3 position;
            public Quaternion rotation;
            public Vector3 scale;
        }

        internal static readonly List<HistoryEntry> History = new();
        internal static readonly Dictionary<Animator, bool> AnimatorStates = new();
        internal static readonly List<BoneBaseline> BoneBaselines = new();
        internal static MapAdminM5Plan plan;
        internal static MapAdminM5SourceCatalogue catalogue;
        internal static MapAdminM5SourceSnapshot source;
        internal static GameObject target;
        internal static Camera mapCamera;
        internal static AnimationClip workingClip;
        internal static GameObject animationRoot;
        internal static Transform[] bones = Array.Empty<Transform>();
        internal static WorkshopContactProbe contactProbe;
        internal static bool bound;
        internal static int historyCursor;
        internal static string statusMessage;

        public static bool Active => bound && plan != null && plan.active;
        public static bool Dirty => plan?.dirty ?? false;
        public static bool HasColliderPreview => plan?.colliderPreview ?? false;
        public static bool ConsumesMapInput => Active && plan != null &&
            (plan.tab == MapAdminM5Tab.Collider && plan.colliderPreview ||
             plan.tab == MapAdminM5Tab.Bones && (plan.boneMouseMove || plan.boneMouseRotate));
        public static string TargetId => plan?.targetId;
        public static string TargetName => plan?.targetName;

        public static void BuildUi(RectTransform canvasRoot, TMPro.TMP_FontAsset approvedFont) =>
            BuildM5Ui(canvasRoot, approvedFont);

        public static void Bind(Camera camera)
        {
            if (!EditorApplication.isPlaying) return;
            mapCamera = camera ?? throw new InvalidOperationException("M5 camera is missing.");
            try
            {
                EnsureRuntimeUi();
                BindM5Ui();
                if (!EnsurePlanAndTarget())
                {
                    bound = true;
                    ApplyUnavailableVisuals();
                    return;
                }
                BindMapInput();
                BindOverlays();
                bound = true;
                if (MapEditorAdminM5State.TrialPresentation)
                {
                    plan.active = true;
                    if (WorkshopTrials.Results.Count > 0) plan.tab = MapAdminM5Tab.Results;
                    SavePlan();
                }
                if (modeButton != null) modeButton.interactable = true;
                ApplyModeVisuals();
                RefreshUi();
            }
            catch (Exception e)
            {
                bound = true;
                plan = null;
                source = null;
                target = null;
                statusMessage = "M5 unavailable: " + e.Message;
                ApplyUnavailableVisuals();
                Debug.LogException(e);
            }
        }

        public static void Unbind()
        {
            bound = false;
            UnbindMapInput();
            UnbindOverlays();
            RestoreAnimationPose();
            DestroyWorkingClip();
            contactProbe?.Dispose();
            contactProbe = null;
            mapCamera = null;
            target = null;
            source = null;
            catalogue = null;
            bones = Array.Empty<Transform>();
            animationRoot = null;
            History.Clear();
            historyCursor = 0;
        }

        public static void Tick()
        {
            if (!bound || !EditorApplication.isPlaying || plan == null) return;
            if (Active)
            {
                if (target == null) ResolveTargetAndSource();
                UpdateOverlays();
                if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
                {
                    if (plan.colliderPreview) CancelColliderPreview();
                    else if (!plan.dirty && !MapEditorAdminM5State.TrialPresentation) ToggleActive();
                }
            }
            RefreshUi();
        }

        public static void ToggleActive()
        {
            if (plan == null) return;
            if (plan.active)
            {
                if (plan.dirty || plan.colliderPreview)
                {
                    SetStatus("M5 содержит несохранённый draft/preview. Сначала Save либо «СБРОСИТЬ M5».");
                    return;
                }
                plan.active = false;
                SavePlan();
                RestoreAnimationPose();
                ApplyModeVisuals();
                return;
            }

            string blocked = ActivationBlockReason();
            if (blocked != null)
            {
                SetStatus(blocked);
                return;
            }
            SyncTargetFromCurrentSelection();
            plan.active = true;
            SavePlan();
            ApplyModeVisuals();
            SetStatus("M5 активен: source остаётся неизменным до явного Save.");
        }

        static string ActivationBlockReason()
        {
            if (MapEditorAdminM5State.TrialPresentation) return null;
            var m1 = MapEditorAdminM1State.LoadVisual();
            if (m1 != null && m1.dirty)
                return "Сначала сохраните/отмените перемещение M1 — M5 не становится вторым writer.";
            if (MapEditorAdminM3Controller.HasPreview)
                return "Сначала завершите или отмените placement preview M3.";
            var m3 = MapEditorAdminM3State.LoadDraft();
            if (m3 != null && m3.dirty)
                return "Сначала сохраните или откатите объектные изменения M3.";
            var m4 = MapEditorAdminM4State.LoadDraft();
            if (m4 != null && (m4.dirty || m4.drawing || m4.roadMode || m4.mapMode))
                return "Сначала завершите M4 roads/maps: M5 не делит writer и карту с незакрытым draft.";
            if (catalogue == null || catalogue.objects == null || catalogue.objects.Count == 0)
                return "M5 source catalogue отсутствует. Пересоберите/open Visual Admin working copy.";
            return null;
        }

        internal static void SetTab(MapAdminM5Tab tab)
        {
            if (plan == null) return;
            plan.tab = tab;
            if (tab != MapAdminM5Tab.Bones) RestoreAnimationPose();
            else SampleAnimation();
            SavePlan();
            ApplyModeVisuals();
        }

        internal static void SelectAdjacentTarget(int direction)
        {
            if (plan == null || catalogue?.objects == null || catalogue.objects.Count == 0) return;
            if (plan.dirty || plan.colliderPreview)
            {
                SetStatus("Нельзя сменить объект с незакрытым M5 draft/preview.");
                return;
            }
            int index = catalogue.objects.FindIndex(x => x.id == plan.targetId);
            if (index < 0) index = 0;
            index = (index + direction) % catalogue.objects.Count;
            if (index < 0) index += catalogue.objects.Count;
            ReplaceTarget(catalogue.objects[index].id, true);
        }

        public static void OnMapSelectionChanged(GameObject root)
        {
            if (!Active || root == null || plan.dirty || plan.colliderPreview) return;
            string id = Identity(root);
            if (!string.IsNullOrEmpty(id) && catalogue?.Find(id) != null && id != plan.targetId)
                ReplaceTarget(id, true);
        }

        static void SyncTargetFromCurrentSelection()
        {
            string id = MapEditorAdminM3Controller.SelectedIds.Length == 1
                ? MapEditorAdminM3Controller.SelectedIds[0]
                : MapEditorAdminM1State.LoadVisual()?.targetId;
            if (string.IsNullOrEmpty(id) || catalogue?.Find(id) == null)
                id = catalogue?.objects?.FirstOrDefault()?.id;
            if (!string.IsNullOrEmpty(id) && id != plan.targetId) ReplaceTarget(id, false);
        }

        internal static bool EnsurePlanAndTarget()
        {
            catalogue = MapEditorAdminM5State.LoadCatalogue();
            if (catalogue?.objects == null || catalogue.objects.Count == 0)
            {
                plan = null;
                source = null;
                target = null;
                statusMessage = "M5 source catalogue is unavailable; reopen Visual Admin from its menu to rebuild it.";
                return false;
            }
            string sourcePath = catalogue.sourceScenePath ??
                                MapEditorAdminM4Workspace.AuthoringSourceScenePath ??
                                MapEditorAdminM1Bootstrap.ScenePath;
            string sourceHash = catalogue?.sourceSceneHash ?? WorkshopPaths.FileHash(sourcePath);
            string selectedId = MapEditorAdminM3Controller.SelectedIds.Length == 1
                ? MapEditorAdminM3Controller.SelectedIds[0]
                : MapEditorAdminM1State.LoadVisual()?.targetId;
            if (string.IsNullOrEmpty(selectedId) || catalogue?.Find(selectedId) == null)
                selectedId = catalogue?.objects?.FirstOrDefault()?.id;

            plan = MapEditorAdminM5State.LoadPlan();
            bool replace = plan == null || !string.Equals(plan.sourceScenePath, sourcePath, StringComparison.Ordinal) ||
                           string.IsNullOrEmpty(plan.targetId) || catalogue?.Find(plan.targetId) == null;
            if (replace)
            {
                plan = NewPlan(selectedId, sourcePath, sourceHash);
                SavePlan();
            }
            else
            {
                plan.selectedScenarios ??= WorkshopTrials.ScenarioNames.ToList();
                plan.poses ??= new List<WorkshopSavedPose>();
                if (!plan.dirty) plan.sourceHash = sourceHash;
            }
            ResolveTargetAndSource();
            RestoreAnimationDraft();
            var bridgeResult = MapEditorAdminM5State.LoadResult();
            if (bridgeResult != null && !string.IsNullOrEmpty(bridgeResult.message))
                statusMessage = bridgeResult.status + " · " + bridgeResult.message;
            return true;
        }

        static MapAdminM5Plan NewPlan(string id, string sourcePath, string sourceHash)
        {
            var snapshot = catalogue?.Find(id) ?? catalogue?.objects?.FirstOrDefault();
            if (snapshot == null)
                throw new InvalidOperationException("M5 source catalogue has no editable objects.");
            return new MapAdminM5Plan
            {
                sourceScenePath = sourcePath,
                sourceHash = sourceHash,
                targetId = snapshot.id,
                targetName = snapshot.displayName,
                active = MapEditorAdminM5State.TrialPresentation,
                tab = MapAdminM5Tab.Physics,
                physicsDraft = Clone(snapshot.physics),
                colliderIndex = 0,
                colliderDraft = snapshot.colliders?.FirstOrDefault()?.Clone(),
                sourceClipPath = snapshot.sourceClipPath,
                sourceClipHash = snapshot.sourceClipHash,
                selectedBonePath = snapshot.bonePaths?.FirstOrDefault(),
                fixedPose = snapshot.fixedPose,
                fixedTime = snapshot.fixedTime,
                loop = snapshot.loop,
                speed = snapshot.speed,
                selectedScenarios = WorkshopTrials.ScenarioNames.ToList(),
                poses = new List<WorkshopSavedPose>()
            };
        }

        static void ReplaceTarget(string id, bool keepActive)
        {
            RestoreAnimationPose();
            DestroyWorkingClip();
            var replacement = NewPlan(id, catalogue.sourceScenePath, catalogue.sourceSceneHash);
            replacement.active = keepActive && plan?.active == true;
            plan = replacement;
            History.Clear();
            historyCursor = 0;
            SavePlan();
            ResolveTargetAndSource();
            RestoreAnimationDraft();
            BindOverlays();
            MapEditorAdminM2Catalog.SetMapSelection(target);
            SetStatus("M5 target: " + plan.targetName);
            ApplyModeVisuals();
        }

        static void ResolveTargetAndSource()
        {
            source = catalogue?.Find(plan.targetId);
            target = FindTarget(plan.targetId);
            if (source == null)
                throw new InvalidOperationException("M5 source snapshot for target is missing.");
            if (target == null)
                throw new InvalidOperationException("M5 target is missing in the visual working scene.");
            plan.targetName = source.displayName;
            contactProbe?.Dispose();
            contactProbe = WorkshopContactProbe.Attach(target);
        }

        static GameObject FindTarget(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var body = WorkshopWorld.InScene<RuntimeCollectibleBody>(scene)
                .FirstOrDefault(x => x.StableInstanceId == id);
            if (body != null) return body.gameObject;
            var author = WorkshopWorld.InScene<WorkshopObjectAuthoring>(scene)
                .FirstOrDefault(x => x.authoringId == id);
            return author != null ? author.gameObject : null;
        }

        static string Identity(GameObject root) => root == null ? null :
            root.GetComponent<RuntimeCollectibleBody>()?.StableInstanceId ??
            root.GetComponent<WorkshopObjectAuthoring>()?.authoringId;

        internal static void UndoM5()
        {
            if (historyCursor <= 0) return;
            historyCursor--;
            plan = JsonUtility.FromJson<MapAdminM5Plan>(History[historyCursor].before);
            ApplyRuntimeDraft();
            SavePlan();
            SetStatus("Отменено: " + History[historyCursor].label);
        }

        internal static void RedoM5()
        {
            if (historyCursor >= History.Count) return;
            var entry = History[historyCursor++];
            plan = JsonUtility.FromJson<MapAdminM5Plan>(entry.after);
            ApplyRuntimeDraft();
            SavePlan();
            SetStatus("Повторено: " + entry.label);
        }

        internal static string SnapshotPlan() => JsonUtility.ToJson(plan);

        internal static void PushHistory(string label, string before)
        {
            string after = SnapshotPlan();
            if (before == after) return;
            if (historyCursor < History.Count)
                History.RemoveRange(historyCursor, History.Count - historyCursor);
            History.Add(new HistoryEntry { label = label, before = before, after = after });
            historyCursor = History.Count;
            SavePlan();
            RefreshUi();
        }

        internal static void SavePlan()
        {
            if (plan == null) return;
            plan.revision++;
            MapEditorAdminM5State.SavePlan(plan);
        }

        static void ApplyRuntimeDraft()
        {
            ResolveTargetAndSource();
            RestoreAnimationDraft();
            UpdateOverlays(true);
        }

        internal static void ResetDraft()
        {
            if (plan == null || source == null) return;
            bool active = plan.active;
            MapAdminM5Tab tab = plan.tab;
            RestoreAnimationPose();
            DestroyWorkingClip();
            plan = NewPlan(source.id, catalogue.sourceScenePath, catalogue.sourceSceneHash);
            plan.active = active;
            plan.tab = tab;
            History.Clear();
            historyCursor = 0;
            SavePlan();
            RestoreAnimationDraft();
            SetStatus("M5 draft и preview сброшены; source не изменён.");
            UpdateOverlays(true);
        }

        internal static void RequestSave()
        {
            if (MapEditorAdminM5State.TrialPresentation || WorkshopTrials.Running)
            {
                SetStatus("Сначала завершите/отмените trial. Source не записывается из симуляции.");
                return;
            }
            if (plan.colliderPreview)
            {
                SetStatus("Autofit preview не является данными. Нажмите Apply либо Cancel.");
                return;
            }
            MapEditorAdminM6BCoordinator.RequestSaveFromPlay("m5-topbar");
        }

        internal static void RetryConflict()
        {
            if (plan == null) return;
            plan.sourceHash = WorkshopPaths.FileHash(plan.sourceScenePath);
            SavePlan();
            RequestSave();
        }

        internal static void SetPhysicsNumber(string field, string raw)
        {
            if (plan?.physicsDraft == null) return;
            if (!TryFloat(raw, out float value))
            {
                SetStatus("Физическое поле требует конечное число.");
                return;
            }
            string before = SnapshotPlan();
            switch (field)
            {
                case "mass": if (value <= 0) { SetStatus("Масса должна быть > 0."); return; } plan.physicsDraft.mass = value; break;
                case "linear": if (value < 0) { SetStatus("Linear damping не может быть отрицательным."); return; } plan.physicsDraft.linearDamping = value; break;
                case "angular": if (value < 0) { SetStatus("Angular damping не может быть отрицательным."); return; } plan.physicsDraft.angularDamping = value; break;
                case "comX": plan.physicsDraft.centerOfMass.x = value; plan.physicsDraft.automaticCenterOfMass = false; break;
                case "comY": plan.physicsDraft.centerOfMass.y = value; plan.physicsDraft.automaticCenterOfMass = false; break;
                case "comZ": plan.physicsDraft.centerOfMass.z = value; plan.physicsDraft.automaticCenterOfMass = false; break;
                default: return;
            }
            plan.physicsDirty = true;
            plan.dirty = true;
            PushHistory("Physics " + field, before);
            SetStatus("Temporary physics draft обновлён; Effective runtime пока не изменён.");
        }

        internal static void TogglePhysicsFlag(string field)
        {
            if (plan?.physicsDraft == null) return;
            string before = SnapshotPlan();
            switch (field)
            {
                case "gravity": plan.physicsDraft.useGravity = !plan.physicsDraft.useGravity; break;
                case "kinematic": plan.physicsDraft.isKinematic = !plan.physicsDraft.isKinematic; break;
                case "freeze": plan.physicsDraft.constraints = plan.physicsDraft.constraints == 0
                        ? (int)RigidbodyConstraints.FreezeAll : 0; break;
                case "autoCom": plan.physicsDraft.automaticCenterOfMass = !plan.physicsDraft.automaticCenterOfMass; break;
                case "collision": plan.physicsDraft.collisionDetectionMode =
                        (plan.physicsDraft.collisionDetectionMode + 1) % Enum.GetValues(typeof(CollisionDetectionMode)).Length; break;
                case "interpolation": plan.physicsDraft.interpolation =
                        (plan.physicsDraft.interpolation + 1) % Enum.GetValues(typeof(RigidbodyInterpolation)).Length; break;
                default: return;
            }
            plan.physicsDirty = true;
            plan.dirty = true;
            PushHistory("Physics " + field, before);
        }

        internal static void SelectCollider(int direction)
        {
            if (source?.colliders == null || source.colliders.Count == 0) return;
            if (plan.colliderDirty || plan.colliderPreview)
            {
                SetStatus("Сначала Apply/Cancel текущую форму collider.");
                return;
            }
            plan.colliderIndex = (plan.colliderIndex + direction) % source.colliders.Count;
            if (plan.colliderIndex < 0) plan.colliderIndex += source.colliders.Count;
            plan.colliderDraft = source.colliders[plan.colliderIndex].Clone();
            plan.colliderAutofit = false;
            SavePlan();
            UpdateOverlays(true);
        }

        internal static void StartAutofitPreview()
        {
            if (target == null || plan == null) return;
            string before = SnapshotPlan();
            Bounds proposal = WorkshopGeometry.Bounds(WorkshopGeometry.VisualVertices(target));
            plan.colliderPreviewBaseline = plan.colliderDraft?.Clone();
            plan.colliderPreviewWasDirty = plan.colliderDirty;
            plan.colliderDraft = new WorkshopColliderDescriptor
            {
                childPath = "",
                kind = "Box",
                componentIndex = 0,
                enabled = true,
                trigger = false,
                center = proposal.center,
                size = proposal.size
            };
            plan.colliderPreview = true;
            plan.colliderAutofit = true;
            plan.colliderMouseResize = false;
            SavePlan();
            PushHistory("Autofit preview", before);
            SetStatus("PREVIEW: source/cache не изменены. Корректируйте и выберите Apply либо Cancel.");
            UpdateOverlays(true);
        }

        internal static void CancelColliderPreview()
        {
            if (plan == null || !plan.colliderPreview) return;
            plan.colliderDraft = plan.colliderPreviewBaseline?.Clone();
            plan.colliderDirty = plan.colliderPreviewWasDirty;
            plan.colliderPreview = false;
            plan.colliderAutofit = false;
            plan.colliderPreviewBaseline = null;
            plan.confirmManualReplacement = false;
            SavePlan();
            SetStatus("Autofit preview отменён: source/profile/cache остались прежними.");
            UpdateOverlays(true);
        }

        internal static void ApplyColliderPreview()
        {
            if (plan == null || !plan.colliderPreview || plan.colliderDraft == null) return;
            if (source.manualColliders && !plan.confirmManualReplacement)
            {
                SetStatus("Manual profile защищён. Включите явное подтверждение замены.");
                return;
            }
            ValidateColliderDraft(plan.colliderDraft);
            string before = SnapshotPlan();
            plan.colliderPreview = false;
            plan.colliderPreviewBaseline = null;
            plan.colliderDirty = true;
            plan.dirty = true;
            PushHistory("Apply autofit draft", before);
            SetStatus("Autofit принят в M5 draft. Реальный collider/cache изменятся только после Save.");
        }

        internal static void AcceptManualColliderDraft()
        {
            if (plan?.colliderDraft == null || plan.colliderPreview) return;
            ValidateColliderDraft(plan.colliderDraft);
            string before = SnapshotPlan();
            plan.colliderAutofit = false;
            plan.colliderDirty = true;
            plan.dirty = true;
            PushHistory("Manual collider draft", before);
            SetStatus("Manual collider принят в draft; source/cache пока неизменны.");
        }

        internal static void SetColliderNumber(string field, string raw)
        {
            if (plan?.colliderDraft == null || !TryFloat(raw, out float value))
            {
                SetStatus("Collider field требует конечное число.");
                return;
            }
            string before = SnapshotPlan();
            switch (field)
            {
                case "cx": plan.colliderDraft.center.x = value; break;
                case "cy": plan.colliderDraft.center.y = value; break;
                case "cz": plan.colliderDraft.center.z = value; break;
                case "sx": plan.colliderDraft.size.x = value; break;
                case "sy": plan.colliderDraft.size.y = value; break;
                case "sz": plan.colliderDraft.size.z = value; break;
                case "radius": plan.colliderDraft.radius = value; break;
                case "height": plan.colliderDraft.height = value; break;
                default: return;
            }
            try { ValidateColliderDraft(plan.colliderDraft); }
            catch (Exception e) { plan = JsonUtility.FromJson<MapAdminM5Plan>(before); SetStatus(e.Message); return; }
            if (!plan.colliderPreview) plan.colliderAutofit = false;
            SavePlan();
            PushHistory("Collider " + field, before);
            UpdateOverlays(true);
        }

        internal static void ToggleColliderOption(string field)
        {
            if (plan?.colliderDraft == null) return;
            switch (field)
            {
                case "trigger": plan.colliderDraft.trigger = !plan.colliderDraft.trigger; break;
                case "enabled": plan.colliderDraft.enabled = !plan.colliderDraft.enabled; break;
                case "axis": plan.colliderDraft.direction = (plan.colliderDraft.direction + 1) % 3; break;
                case "mouse": plan.colliderMouseResize = !plan.colliderMouseResize; break;
                case "confirm": plan.confirmManualReplacement = !plan.confirmManualReplacement; break;
                default: return;
            }
            SavePlan();
            UpdateOverlays(true);
        }

        static void ValidateColliderDraft(WorkshopColliderDescriptor descriptor)
        {
            if (descriptor == null) throw new InvalidOperationException("Collider draft отсутствует.");
            RequireFinite(descriptor.center, "Collider center");
            if (descriptor.kind == "Box") WorkshopScaleMath.RequirePositive(descriptor.size, "Collider size");
            if (descriptor.kind == "Sphere" && (!float.IsFinite(descriptor.radius) || descriptor.radius <= 0))
                throw new InvalidOperationException("Sphere radius должен быть > 0.");
            if (descriptor.kind == "Capsule" && (!float.IsFinite(descriptor.radius) || descriptor.radius <= 0 ||
                !float.IsFinite(descriptor.height) || descriptor.height < descriptor.radius * 2 || descriptor.direction is < 0 or > 2))
                throw new InvalidOperationException("Capsule: radius > 0, height ≥ 2×radius, axis X/Y/Z.");
        }

        internal static void SelectBone(int direction)
        {
            if (bones.Length == 0) return;
            int index = Array.FindIndex(bones, x => BonePath(x) == plan.selectedBonePath);
            if (index < 0) index = 0;
            index = (index + direction) % bones.Length;
            if (index < 0) index += bones.Length;
            plan.selectedBonePath = BonePath(bones[index]);
            SavePlan();
            SampleAnimation();
        }

        internal static Transform SelectedBone => animationRoot == null || string.IsNullOrEmpty(plan?.selectedBonePath)
            ? null : animationRoot.transform.Find(plan.selectedBonePath);

        internal static void SetBoneNumber(string field, string raw)
        {
            var bone = SelectedBone;
            if (bone == null || !TryFloat(raw, out float value))
            {
                SetStatus("Bone field требует существующую кость и конечное число.");
                return;
            }
            string before = SnapshotPlan();
            BeginAnimationPreview();
            Vector3 position = bone.localPosition;
            Vector3 rotation = bone.localEulerAngles;
            switch (field)
            {
                case "px": position.x = value; break;
                case "py": position.y = value; break;
                case "pz": position.z = value; break;
                case "rx": rotation.x = value; break;
                case "ry": rotation.y = value; break;
                case "rz": rotation.z = value; break;
                default: return;
            }
            bone.SetLocalPositionAndRotation(position, Quaternion.Euler(rotation));
            RecordBoneKeyInternal(bone);
            CommitAnimationDraft("Bone " + field, before);
        }

        internal static void SetTimeline(string raw)
        {
            if (!TryFloat(raw, out float value) || value < 0)
            {
                SetStatus("Timeline time должен быть конечным и неотрицательным.");
                return;
            }
            plan.timelineTime = value;
            plan.timelineDuration = Mathf.Max(.1f, Mathf.Max(plan.timelineDuration, value));
            SavePlan();
            SampleAnimation();
        }

        internal static void SetTimelineDuration(string raw)
        {
            if (!TryFloat(raw, out float value) || value <= 0)
            {
                SetStatus("Timeline duration должен быть > 0.");
                return;
            }
            plan.timelineDuration = value;
            plan.timelineTime = Mathf.Clamp(plan.timelineTime, 0, value);
            SavePlan();
            SampleAnimation();
        }

        internal static void RecordSelectedBone()
        {
            var bone = SelectedBone;
            if (bone == null) return;
            string before = SnapshotPlan();
            BeginAnimationPreview();
            RecordBoneKeyInternal(bone);
            CommitAnimationDraft("Record bone key", before);
        }

        internal static void RecordFullPose()
        {
            if (bones.Length == 0) return;
            string before = SnapshotPlan();
            BeginAnimationPreview();
            foreach (var bone in bones) RecordBoneKeyInternal(bone);
            CommitAnimationDraft("Record full pose", before);
        }

        internal static void DeleteTimelineKeys()
        {
            EnsureWorkingClip();
            string before = SnapshotPlan();
            WorkshopAnimation.DeleteKeysAt(workingClip, plan.timelineTime);
            CommitAnimationDraft("Delete timeline keys", before);
        }

        internal static void CopyTimelineKeys(bool move)
        {
            EnsureWorkingClip();
            if (plan.copiedKeyTime < 0)
            {
                plan.copiedKeyTime = plan.timelineTime;
                SavePlan();
                SetStatus("Source key time сохранён: " + plan.copiedKeyTime.ToString("0.###", CultureInfo.InvariantCulture));
                return;
            }
            string before = SnapshotPlan();
            WorkshopAnimation.TransferKeys(workingClip, plan.copiedKeyTime, plan.timelineTime, move, false);
            if (move) plan.copiedKeyTime = plan.timelineTime;
            CommitAnimationDraft(move ? "Move timeline keys" : "Copy timeline keys", before);
        }

        internal static void CapturePose()
        {
            if (animationRoot == null || bones.Length == 0) return;
            string before = SnapshotPlan();
            var pose = WorkshopAnimation.CapturePose(animationRoot, bones,
                "Pose " + (plan.poses.Count + 1).ToString(CultureInfo.InvariantCulture));
            plan.poses.Add(pose);
            plan.poseIndex = plan.poses.Count - 1;
            PushHistory("Capture pose", before);
            SetStatus("Pose сохранена в M5 draft, не в source asset.");
        }

        internal static void ApplyPose()
        {
            if (plan.poses == null || plan.poses.Count == 0 || animationRoot == null) return;
            plan.poseIndex = Mathf.Clamp(plan.poseIndex, 0, plan.poses.Count - 1);
            string before = SnapshotPlan();
            BeginAnimationPreview();
            WorkshopAnimation.ApplyPose(plan.poses[plan.poseIndex], animationRoot);
            foreach (var bone in bones) RecordBoneKeyInternal(bone);
            CommitAnimationDraft("Pose to timeline", before);
        }

        internal static void SelectPose(int direction)
        {
            if (plan.poses == null || plan.poses.Count == 0) return;
            plan.poseIndex = (plan.poseIndex + direction) % plan.poses.Count;
            if (plan.poseIndex < 0) plan.poseIndex += plan.poses.Count;
            SavePlan();
        }

        internal static void ToggleBoneMouse(string mode)
        {
            if (mode == "move")
            {
                plan.boneMouseMove = !plan.boneMouseMove;
                if (plan.boneMouseMove) plan.boneMouseRotate = false;
            }
            else
            {
                plan.boneMouseRotate = !plan.boneMouseRotate;
                if (plan.boneMouseRotate) plan.boneMouseMove = false;
            }
            SavePlan();
        }

        internal static void TogglePoseMode()
        {
            plan.fixedPose = !plan.fixedPose;
            SavePlan();
        }

        internal static void SetFixedTime(string raw)
        {
            if (!TryFloat(raw, out float value) || value < 0)
            {
                SetStatus("Fixed pose time должен быть ≥ 0.");
                return;
            }
            plan.fixedTime = value;
            SavePlan();
        }

        internal static void RequestTrial(bool batch, bool manual)
        {
            if (plan == null || source == null) return;
            if (plan.dirty)
            {
                SetStatus("Сначала Save M5: trial должен тестировать сохранённый профиль, а не эфемерный preview.");
                return;
            }
            if (plan.selectedScenarios == null || plan.selectedScenarios.Count == 0)
            {
                SetStatus("Выберите хотя бы один scenario.");
                return;
            }
            var ids = batch && MapEditorAdminM3Controller.SelectedIds.Length > 0
                ? MapEditorAdminM3Controller.SelectedIds.Where(x => catalogue?.Find(x) != null).Distinct().Take(64).ToList()
                : new List<string> { plan.targetId };
            if (ids.Count == 0) ids.Add(plan.targetId);
            var request = new MapAdminM5TrialRequest
            {
                operationId = Guid.NewGuid().ToString("N"),
                action = manual ? "MANUAL" : "RUN",
                sourceScenePath = plan.sourceScenePath,
                sourceHash = plan.sourceHash,
                targetId = plan.targetId,
                targetIds = ids,
                scenarios = new List<string>(plan.selectedScenarios),
                isolated = plan.trialIsolated,
                seed = plan.trialSeed,
                limit = plan.trialLimit,
                openingOverride = plan.trialOpeningOverride,
                fixedPose = plan.fixedPose,
                fixedTime = plan.fixedTime
            };
            MapEditorAdminM5State.SaveTrialRequest(request);
            SetStatus(manual
                ? "Открываю реальную manual simulation через WorkshopTrials."
                : "Открываю production-path scenarios через WorkshopTrials.");
            MapEditorAdminM1SaveBridge.ExitForCommit();
        }

        internal static void ToggleScenario(int index)
        {
            var all = WorkshopTrials.ScenarioNames;
            if (index < 0 || index >= all.Count) return;
            string value = all[index];
            plan.selectedScenarios ??= new List<string>();
            if (plan.selectedScenarios.Contains(value)) plan.selectedScenarios.Remove(value);
            else plan.selectedScenarios.Add(value);
            SavePlan();
        }

        internal static void SetTrialNumber(string field, string raw)
        {
            if (field == "seed")
            {
                if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) &&
                    !int.TryParse(raw, NumberStyles.Integer, CultureInfo.CurrentCulture, out value))
                {
                    SetStatus("Seed должен быть целым числом.");
                    return;
                }
                plan.trialSeed = value;
            }
            else
            {
                if (!TryFloat(raw, out float value)) { SetStatus("Trial field требует конечное число."); return; }
                if (field == "limit")
                {
                    if (value < .25f || value > 120f) { SetStatus("Trial limit: 0,25–120 с."); return; }
                    plan.trialLimit = value;
                }
                else if (field == "opening")
                {
                    if (value < 0) { SetStatus("Opening: 0 (auto) либо положительное число."); return; }
                    plan.trialOpeningOverride = value;
                }
            }
            SavePlan();
        }

        internal static void PauseResumeTrial()
        {
            if (!EditorApplication.isPlaying) return;
            EditorApplication.isPaused = !EditorApplication.isPaused;
            SetStatus(EditorApplication.isPaused ? "Simulation paused; M5 UI использует editor/unscaled update." : "Simulation resumed.");
        }

        internal static void StepTrial()
        {
            try { WorkshopTrials.Step(); SetStatus(WorkshopTrials.StatusMessage); }
            catch (Exception e) { SetStatus(e.Message); }
        }

        internal static void ResetTrial()
        {
            try { WorkshopTrials.ResetVisualAdminSession(); SetStatus(WorkshopTrials.StatusMessage); }
            catch (Exception e) { SetStatus(e.Message); }
        }

        internal static void CancelTrial()
        {
            WorkshopTrials.Cancel();
            SetStatus(WorkshopTrials.StatusMessage);
        }

        internal static MapAdminM5TrialRequest CreateReturnToAuthoringRequest(MapAdminM5Plan current)
        {
            if (current == null || string.IsNullOrEmpty(current.targetId))
                throw new InvalidOperationException("M5 return target is missing.");
            return new MapAdminM5TrialRequest
            {
                operationId = Guid.NewGuid().ToString("N"),
                action = "RETURN",
                sourceScenePath = current.sourceScenePath,
                sourceHash = current.sourceHash,
                targetId = current.targetId,
                targetIds = new List<string> { current.targetId }
            };
        }

        internal static void ReturnToAuthoring()
        {
            if (!EditorApplication.isPlaying || !MapEditorAdminM5State.TrialPresentation)
            {
                SetStatus("Возврат доступен только из Trial/Results presentation.");
                return;
            }

            if (WorkshopTrials.Running) WorkshopTrials.Cancel();
            WorkshopTrials.VisualReplayPrepared = null;
            MapEditorAdminM5State.SaveTrialRequest(CreateReturnToAuthoringRequest(plan));
            SetStatus("Возвращаюсь к редактированию через существующий M5 bridge request.");
            MapEditorAdminM1SaveBridge.ExitForCommit();
        }

        internal static void SelectResult(int direction)
        {
            int count = WorkshopTrials.Results.Count;
            if (count == 0) return;
            plan.resultIndex = (plan.resultIndex + direction) % count;
            if (plan.resultIndex < 0) plan.resultIndex += count;
            SavePlan();
        }

        internal static WorkshopTrialResult SelectedResult
        {
            get
            {
                var results = WorkshopTrials.Results;
                if (results.Count == 0) return null;
                plan.resultIndex = Mathf.Clamp(plan.resultIndex, 0, results.Count - 1);
                return results[plan.resultIndex];
            }
        }

        internal static bool SelectedResultStale()
        {
            var result = SelectedResult;
            if (result == null) return false;
            if (WorkshopPaths.FileHash(result.scenePath) != result.sceneHash) return true;
            var snapshot = catalogue?.Find(result.bodyId);
            return snapshot != null && !string.Equals(snapshot.objectFingerprint, result.bodyHash, StringComparison.Ordinal);
        }

        internal static void RequestReplay()
        {
            var result = SelectedResult;
            if (result == null) { SetStatus("Нет результата для Replay."); return; }
            MapEditorAdminM5State.SaveTrialRequest(new MapAdminM5TrialRequest
            {
                operationId = Guid.NewGuid().ToString("N"),
                action = "REPLAY",
                sourceScenePath = plan.sourceScenePath,
                sourceHash = plan.sourceHash,
                targetId = result.bodyId,
                replayResultIndex = plan.resultIndex
            });
            SetStatus(SelectedResultStale()
                ? "Result STALE: Replay восстановит сохранённые условия, старый PASS не переносится."
                : "Replay: восстанавливаю сохранённые условия через WorkshopTrials.");
            MapEditorAdminM1SaveBridge.ExitForCommit();
        }

        internal static void RestoreAnimationDraft()
        {
            DestroyWorkingClip();
            if (target == null || plan == null) return;
            animationRoot = WorkshopAnimation.ResolveAnimationRoot(target);
            bones = WorkshopAnimation.EditableBones(target);
            if (string.IsNullOrEmpty(plan.selectedBonePath) && bones.Length > 0)
                plan.selectedBonePath = BonePath(bones[0]);
            try
            {
                if (plan.animationClip == null)
                {
                    AnimationClip sourceClip = null;
                    if (!string.IsNullOrEmpty(plan.sourceClipPath) &&
                        WorkshopPaths.FileHash(plan.sourceClipPath) == plan.sourceClipHash)
                        sourceClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(plan.sourceClipPath);
                    workingClip = WorkshopAnimation.CreateVisualDraft(target, sourceClip);
                    plan.animationClip = WorkshopAnimation.CaptureClip(workingClip);
                    plan.timelineDuration = Mathf.Max(.1f, workingClip.length);
                    SavePlan();
                }
                else workingClip = WorkshopAnimation.RestoreClip(plan.animationClip);
                workingClip.hideFlags = HideFlags.DontSave;
            }
            catch (Exception e)
            {
                workingClip = new AnimationClip { name = target.name + "_M5", frameRate = 30f, hideFlags = HideFlags.DontSave };
                plan.animationClip = WorkshopAnimation.CaptureClip(workingClip);
                statusMessage = "Source clip не редактируется напрямую: " + e.Message + " Создан пустой bone-pose draft.";
                SavePlan();
            }
        }

        internal static void EnsureWorkingClip()
        {
            if (workingClip == null) RestoreAnimationDraft();
            if (workingClip == null) throw new InvalidOperationException("Animation draft unavailable.");
        }

        internal static void BeginAnimationPreview()
        {
            if (animationRoot == null) throw new InvalidOperationException("Animation root отсутствует.");
            if (BoneBaselines.Count == 0)
            {
                foreach (var transform in animationRoot.GetComponentsInChildren<Transform>(true))
                    if (transform != animationRoot.transform)
                        BoneBaselines.Add(new BoneBaseline
                        {
                            bone = transform,
                            position = transform.localPosition,
                            rotation = transform.localRotation,
                            scale = transform.localScale
                        });
                foreach (var animator in animationRoot.GetComponentsInChildren<Animator>(true))
                {
                    if (!AnimatorStates.ContainsKey(animator)) AnimatorStates.Add(animator, animator.enabled);
                    animator.enabled = false;
                }
            }
        }

        internal static void RestoreAnimationPose()
        {
            foreach (var pose in BoneBaselines)
                if (pose.bone != null)
                {
                    pose.bone.SetLocalPositionAndRotation(pose.position, pose.rotation);
                    pose.bone.localScale = pose.scale;
                }
            BoneBaselines.Clear();
            foreach (var pair in AnimatorStates)
                if (pair.Key != null) pair.Key.enabled = pair.Value;
            AnimatorStates.Clear();
            if (target != null && target.TryGetComponent<RuntimeCollectibleBody>(out var body))
            {
                try { body.WorkshopInvalidatePose(); }
                catch { }
            }
        }

        internal static void SampleAnimation()
        {
            if (!Active || plan?.tab != MapAdminM5Tab.Bones || animationRoot == null || workingClip == null) return;
            BeginAnimationPreview();
            foreach (var pose in BoneBaselines)
                if (pose.bone != null)
                {
                    pose.bone.SetLocalPositionAndRotation(pose.position, pose.rotation);
                    pose.bone.localScale = pose.scale;
                }
            if (workingClip.length > 0)
                workingClip.SampleAnimation(animationRoot, Mathf.Clamp(plan.timelineTime, 0, Mathf.Max(plan.timelineDuration, workingClip.length)));
            if (target.TryGetComponent<RuntimeCollectibleBody>(out var body)) body.WorkshopInvalidatePose();
        }

        internal static void RecordBoneKeyInternal(Transform bone)
        {
            EnsureWorkingClip();
            if (animationRoot == null || bone == null) throw new InvalidOperationException("Bone unavailable.");
            WorkshopAnimation.SetBoneKey(workingClip, animationRoot, bone, plan.timelineTime);
            plan.timelineDuration = Mathf.Max(plan.timelineDuration, plan.timelineTime, workingClip.length);
        }

        internal static void CommitAnimationDraft(string label, string before)
        {
            plan.animationClip = WorkshopAnimation.CaptureClip(workingClip);
            plan.animationDirty = true;
            plan.dirty = true;
            PushHistory(label, before);
            SetStatus("Animation draft обновлён; source clip hash остаётся неизменным до и после Save.");
            if (target != null && target.TryGetComponent<RuntimeCollectibleBody>(out var body)) body.WorkshopInvalidatePose();
        }

        internal static string BonePath(Transform bone) => animationRoot == null || bone == null ? null :
            AnimationUtility.CalculateTransformPath(bone, animationRoot.transform);

        static void DestroyWorkingClip()
        {
            if (workingClip != null && !EditorUtility.IsPersistent(workingClip))
                UnityEngine.Object.DestroyImmediate(workingClip);
            workingClip = null;
        }

        internal static WorkshopPhysicsDescriptor EffectivePhysics()
        {
            if (target == null || target.GetComponent<Rigidbody>() == null) return null;
            return WorkshopObjects.DescribePhysics(target);
        }

        internal static string TemporaryPhysicsOwner()
        {
            if (target == null) return "UNAVAILABLE";
            var rb = target.GetComponent<Rigidbody>();
            if (rb == null) return "UNAVAILABLE: Rigidbody missing";
            var body = target.GetComponent<RuntimeCollectibleBody>();
            bool frozen = body != null && rb.isKinematic && source?.physics != null && !source.physics.isKinematic &&
                          !MapEditorAdminM5State.TrialPresentation;
            return frozen ? "VisualAdminFreeze (temporary Game View owner)" :
                WorkshopTrials.Running ? "WorkshopTrials/runtime simulation" : "Runtime Rigidbody";
        }

        internal static string ResultSummary(WorkshopTrialResult result)
        {
            if (result == null) return "WAITING · результат ещё не создан.";
            bool stale = SelectedResultStale();
            var normalized = WorkshopTrials.Normalize(result, stale);
            string actual = normalized.status + $" · score={normalized.scoreEvents} · ticks={normalized.ticks} · {normalized.elapsed:0.00}s";
            return (stale ? "STALE · " : "") + "ОЖИДАНИЕ " + result.expected + "\nФАКТ " + actual +
                   "\n" + WorkshopTrials.ProblemSummary(result) +
                   "\nconditions: " + (string.IsNullOrEmpty(result.conditionsPath) ? "missing" : result.conditionsPath) +
                   "\nsnapshot: " + (string.IsNullOrEmpty(result.screenshot) ? "missing" : result.screenshot);
        }

        internal static bool TryFloat(string raw, out float value)
        {
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !float.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) return false;
            return float.IsFinite(value);
        }

        internal static void RequireFinite(Vector3 value, string label)
        {
            if (!float.IsFinite(value.x) || !float.IsFinite(value.y) || !float.IsFinite(value.z))
                throw new InvalidOperationException(label + " must be finite.");
        }

        static T Clone<T>(T value) where T : class => value == null ? null :
            JsonUtility.FromJson<T>(JsonUtility.ToJson(value));
    }
}
