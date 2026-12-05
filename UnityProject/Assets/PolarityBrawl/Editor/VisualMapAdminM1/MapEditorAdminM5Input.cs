using System;
using System.Collections.Generic;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public static partial class MapEditorAdminM5Controller
    {
        static readonly List<EventTrigger.Entry> M5TriggerEntries = new();
        static EventTrigger m5MapTrigger;
        static bool m5Dragging;
        static string m5DragBefore;
        static Vector2 m5DragScreen;
        static Plane m5DragPlane;
        static Vector3 m5DragWorld;
        static WorkshopColliderDescriptor m5DragCollider;
        static Vector3 m5BoneWorld;
        static Quaternion m5BoneRotation;

        static void BindMapInput()
        {
            UnbindMapInput();
            var surface = GameObject.Find("Map Input") ?? throw new InvalidOperationException("Map Input is missing.");
            m5MapTrigger = surface.GetComponent<EventTrigger>() ?? surface.AddComponent<EventTrigger>();
            AddM5Trigger(EventTriggerType.PointerDown, data => M5PointerDown((PointerEventData)data));
            AddM5Trigger(EventTriggerType.Drag, data => M5PointerDrag((PointerEventData)data));
            AddM5Trigger(EventTriggerType.PointerUp, data => M5PointerUp((PointerEventData)data));
        }

        static void UnbindMapInput()
        {
            if (m5MapTrigger != null)
                foreach (var entry in M5TriggerEntries) m5MapTrigger.triggers.Remove(entry);
            M5TriggerEntries.Clear();
            m5MapTrigger = null;
            m5Dragging = false;
        }

        static void AddM5Trigger(EventTriggerType type, UnityEngine.Events.UnityAction<BaseEventData> action)
        {
            var entry = new EventTrigger.Entry { eventID = type, callback = new EventTrigger.TriggerEvent() };
            entry.callback.AddListener(action);
            m5MapTrigger.triggers.Add(entry);
            M5TriggerEntries.Add(entry);
        }

        static void M5PointerDown(PointerEventData data)
        {
            if (!ConsumesMapInput || data.button != PointerEventData.InputButton.Left || target == null) return;
            m5DragBefore = SnapshotPlan();
            m5DragScreen = data.position;
            m5Dragging = true;
            if (plan.tab == MapAdminM5Tab.Collider)
            {
                if (plan.colliderDraft == null) { m5Dragging = false; return; }
                m5DragCollider = plan.colliderDraft.Clone();
                Vector3 centre = target.transform.TransformPoint(plan.colliderDraft.center);
                m5DragPlane = new Plane(Vector3.up, centre);
                WorldPoint(data.position, m5DragPlane, out m5DragWorld);
                SetStatus(plan.colliderMouseResize
                    ? "Collider preview resize: drag horizontally/vertically."
                    : "Collider preview move: drag on support plane.");
                return;
            }
            var bone = SelectedBone;
            if (bone == null) { m5Dragging = false; return; }
            BeginAnimationPreview();
            m5BoneWorld = bone.position;
            m5BoneRotation = bone.localRotation;
            m5DragPlane = new Plane(mapCamera.transform.forward, bone.position);
            WorldPoint(data.position, m5DragPlane, out m5DragWorld);
            SetStatus(plan.boneMouseMove
                ? "Bone move: drag; release writes one key."
                : "Bone rotate: horizontal drag; release writes one key.");
        }

        static void M5PointerDrag(PointerEventData data)
        {
            if (!m5Dragging || !ConsumesMapInput) return;
            if (plan.tab == MapAdminM5Tab.Collider)
            {
                if (plan.colliderMouseResize)
                {
                    float dx = (data.position.x - m5DragScreen.x) * .01f;
                    float dy = (data.position.y - m5DragScreen.y) * .01f;
                    if (plan.colliderDraft.kind == "Sphere")
                        plan.colliderDraft.radius = Mathf.Max(.01f, m5DragCollider.radius + dx);
                    else if (plan.colliderDraft.kind == "Capsule")
                    {
                        plan.colliderDraft.radius = Mathf.Max(.01f, m5DragCollider.radius + dx);
                        plan.colliderDraft.height = Mathf.Max(plan.colliderDraft.radius * 2, m5DragCollider.height + dy);
                    }
                    else
                    {
                        plan.colliderDraft.size = new Vector3(
                            Mathf.Max(.01f, m5DragCollider.size.x + dx),
                            Mathf.Max(.01f, m5DragCollider.size.y + dy),
                            Mathf.Max(.01f, m5DragCollider.size.z + dx));
                    }
                }
                else if (WorldPoint(data.position, m5DragPlane, out var world))
                {
                    Vector3 delta = world - m5DragWorld;
                    plan.colliderDraft.center = m5DragCollider.center + target.transform.InverseTransformVector(delta);
                }
                SavePlan();
                UpdateOverlays(true);
                return;
            }

            var bone = SelectedBone;
            if (bone == null) return;
            if (plan.boneMouseMove && WorldPoint(data.position, m5DragPlane, out var point))
                bone.position = m5BoneWorld + (point - m5DragWorld);
            else if (plan.boneMouseRotate)
                bone.localRotation = Quaternion.Euler(0, (data.position.x - m5DragScreen.x) * .4f, 0) * m5BoneRotation;
            if (target.TryGetComponent<PolarityBrawl.Runtime.RuntimeCollectibleBody>(out var body))
                body.WorkshopInvalidatePose();
        }

        static void M5PointerUp(PointerEventData data)
        {
            if (!m5Dragging) return;
            m5Dragging = false;
            if (plan.tab == MapAdminM5Tab.Collider)
            {
                try
                {
                    ValidateColliderDraft(plan.colliderDraft);
                    PushHistory("Mouse collider correction", m5DragBefore);
                    SetStatus("Collider preview исправлен одной reversible операцией.");
                }
                catch (Exception e)
                {
                    plan = JsonUtility.FromJson<MapAdminM5Plan>(m5DragBefore);
                    SetStatus(e.Message);
                }
                UpdateOverlays(true);
                return;
            }

            var bone = SelectedBone;
            if (bone == null) return;
            try
            {
                RecordBoneKeyInternal(bone);
                CommitAnimationDraft(plan.boneMouseMove ? "Mouse bone move" : "Mouse bone rotate", m5DragBefore);
            }
            catch (Exception e)
            {
                plan = JsonUtility.FromJson<MapAdminM5Plan>(m5DragBefore);
                RestoreAnimationDraft();
                SetStatus(e.Message);
            }
        }

        static bool WorldPoint(Vector2 screen, Plane plane, out Vector3 point)
        {
            var ray = mapCamera.ScreenPointToRay(screen);
            if (plane.Raycast(ray, out float distance))
            {
                point = ray.GetPoint(distance);
                return true;
            }
            point = default;
            return false;
        }
    }
}
