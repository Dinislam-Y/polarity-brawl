using System;
using System.Collections.Generic;
using System.Linq;
using PolarityBrawl.Authoring;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    [Serializable]
    public sealed class WorkshopColliderDescriptor
    {
        public string childPath;
        public string kind;
        public int componentIndex;
        public bool enabled = true;
        public bool trigger;
        public Vector3 center;
        public Vector3 size = Vector3.one;
        public float radius = .5f;
        public float height = 2f;
        public int direction = 1;

        public WorkshopColliderDescriptor Clone() => JsonUtility.FromJson<WorkshopColliderDescriptor>(JsonUtility.ToJson(this));
    }

    [Serializable]
    public sealed class WorkshopPhysicsDescriptor
    {
        public float mass = 1f;
        public float linearDamping;
        public float angularDamping = .05f;
        public bool useGravity = true;
        public bool isKinematic;
        public int constraints;
        public int collisionDetectionMode;
        public int interpolation;
        public Vector3 centerOfMass;
        public bool automaticCenterOfMass = true;
    }

    public static partial class WorkshopObjects
    {
        public static WorkshopPhysicsDescriptor DescribePhysics(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var rb = root.GetComponent<Rigidbody>() ?? throw new InvalidOperationException("У выбранного объекта нет Rigidbody.");
            bool automaticCenterOfMass = rb.automaticCenterOfMass;
            Vector3 centerOfMass = rb.centerOfMass;
            if (!EditorApplication.isPlaying)
            {
                // In EditMode Unity serializes the authored COM correctly but the public
                // Rigidbody getter may still expose the inactive PhysX body's default.
                // The source catalogue must report the saved owner, not that stale cache.
                var serialized = new SerializedObject(rb);
                serialized.Update();
                automaticCenterOfMass = serialized.FindProperty("m_ImplicitCom")?.boolValue ??
                                        rb.automaticCenterOfMass;
                centerOfMass = serialized.FindProperty("m_CenterOfMass")?.vector3Value ?? rb.centerOfMass;
            }
            return new WorkshopPhysicsDescriptor
            {
                mass = rb.mass,
                linearDamping = rb.linearDamping,
                angularDamping = rb.angularDamping,
                useGravity = rb.useGravity,
                isKinematic = rb.isKinematic,
                constraints = (int)rb.constraints,
                collisionDetectionMode = (int)rb.collisionDetectionMode,
                interpolation = (int)rb.interpolation,
                centerOfMass = centerOfMass,
                automaticCenterOfMass = automaticCenterOfMass
            };
        }

        public static void SetPhysics(GameObject root, WorkshopPhysicsDescriptor values)
        {
            if (!WorkshopCommand.Active)
            {
                WorkshopCommand.Run("Параметры физики", () => SetPhysics(root, values));
                return;
            }
            WorkshopWorld.RequireEdit();
            RequireEditable(root);
            if (values == null) throw new ArgumentNullException(nameof(values));
            if (!float.IsFinite(values.mass) || values.mass <= 0 ||
                !float.IsFinite(values.linearDamping) || values.linearDamping < 0 ||
                !float.IsFinite(values.angularDamping) || values.angularDamping < 0 ||
                !float.IsFinite(values.centerOfMass.sqrMagnitude))
                throw new ArgumentException("Масса должна быть положительной, а демпфирование и центр масс — конечными.");
            if (!Enum.IsDefined(typeof(CollisionDetectionMode), values.collisionDetectionMode) ||
                !Enum.IsDefined(typeof(RigidbodyInterpolation), values.interpolation))
                throw new ArgumentException("Неизвестный режим Rigidbody.");

            var rb = root.GetComponent<Rigidbody>() ?? throw new InvalidOperationException("У выбранного объекта нет Rigidbody.");
            // Keep mass ownership and scale/reference math on the canonical Workshop path.
            // SetMassCore deliberately defers invalidation so this whole panel becomes one
            // reversible command and refreshes the runtime caches exactly once.
            SetMassCore(root, values.mass, false);
            WorkshopJournal.Edit("Параметры физики", rb, () =>
            {
                rb.linearDamping = values.linearDamping;
                rb.angularDamping = values.angularDamping;
                rb.useGravity = values.useGravity;
                rb.isKinematic = values.isKinematic;
                rb.constraints = (RigidbodyConstraints)values.constraints;
                rb.collisionDetectionMode = (CollisionDetectionMode)values.collisionDetectionMode;
                rb.interpolation = (RigidbodyInterpolation)values.interpolation;
                // Unity 6 persists COM ownership in m_ImplicitCom, while the live
                // PhysX body still needs the public Rigidbody API refreshed. Apply
                // both sides in that order; otherwise the scene can serialize a manual
                // COM while the effective body keeps the old automatic value.
                var serialized = new SerializedObject(rb);
                serialized.Update();
                var implicitCom = serialized.FindProperty("m_ImplicitCom") ??
                    throw new InvalidOperationException("Rigidbody m_ImplicitCom is unavailable.");
                var centerOfMass = serialized.FindProperty("m_CenterOfMass") ??
                    throw new InvalidOperationException("Rigidbody m_CenterOfMass is unavailable.");
                implicitCom.boolValue = values.automaticCenterOfMass;
                if (!values.automaticCenterOfMass) centerOfMass.vector3Value = values.centerOfMass;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            });
            var verification = new SerializedObject(rb);
            verification.Update();
            bool savedAutomatic = verification.FindProperty("m_ImplicitCom")?.boolValue ??
                                  throw new InvalidOperationException("Rigidbody COM ownership could not be verified.");
            Vector3 savedCenter = verification.FindProperty("m_CenterOfMass")?.vector3Value ??
                                  throw new InvalidOperationException("Rigidbody COM value could not be verified.");
            if (savedAutomatic != values.automaticCenterOfMass ||
                (!values.automaticCenterOfMass &&
                 (savedCenter - values.centerOfMass).sqrMagnitude > 1e-8f))
                throw new InvalidOperationException(
                    $"Saved Rigidbody center-of-mass state did not match the M5 draft: " +
                    $"draftAuto={values.automaticCenterOfMass}, savedAuto={savedAutomatic}, " +
                    $"draft={values.centerOfMass}, saved={savedCenter}.");
            Invalidate(root, true);
        }

        public static List<WorkshopColliderDescriptor> DescribeColliders(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            var result = new List<WorkshopColliderDescriptor>();
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
            {
                string kind = collider switch
                {
                    BoxCollider => "Box",
                    SphereCollider => "Sphere",
                    CapsuleCollider => "Capsule",
                    MeshCollider => "Mesh",
                    _ => collider.GetType().Name
                };
                var descriptor = new WorkshopColliderDescriptor
                {
                    childPath = WorkshopJournal.PathFrom(root.transform, collider.transform),
                    kind = kind,
                    componentIndex = Array.IndexOf(collider.GetComponents(collider.GetType()), collider),
                    enabled = collider.enabled,
                    trigger = collider.isTrigger
                };
                if (collider is BoxCollider box)
                {
                    descriptor.center = box.center;
                    descriptor.size = box.size;
                }
                else if (collider is SphereCollider sphere)
                {
                    descriptor.center = sphere.center;
                    descriptor.radius = sphere.radius;
                }
                else if (collider is CapsuleCollider capsule)
                {
                    descriptor.center = capsule.center;
                    descriptor.radius = capsule.radius;
                    descriptor.height = capsule.height;
                    descriptor.direction = capsule.direction;
                }
                else
                {
                    var bounds = collider.bounds;
                    descriptor.center = root.transform.InverseTransformPoint(bounds.center);
                    descriptor.size = root.transform.InverseTransformVector(bounds.size);
                }
                result.Add(descriptor);
            }
            return result;
        }

        public static Collider ResolveCollider(GameObject root, WorkshopColliderDescriptor descriptor)
        {
            if (root == null || descriptor == null) return null;
            var transform = string.IsNullOrEmpty(descriptor.childPath)
                ? root.transform
                : WorkshopJournal.Follow(root.transform, descriptor.childPath);
            if (transform == null) return null;
            Type type = descriptor.kind switch
            {
                "Box" => typeof(BoxCollider),
                "Sphere" => typeof(SphereCollider),
                "Capsule" => typeof(CapsuleCollider),
                "Mesh" => typeof(MeshCollider),
                _ => typeof(Collider)
            };
            var candidates = transform.GetComponents(type).OfType<Collider>().ToArray();
            return descriptor.componentIndex >= 0 && descriptor.componentIndex < candidates.Length
                ? candidates[descriptor.componentIndex]
                : null;
        }

        public static void ConfigureCollider(GameObject root, WorkshopColliderDescriptor descriptor)
        {
            if (!WorkshopCommand.Active)
            {
                WorkshopCommand.Run("Форма коллайдера", () => ConfigureCollider(root, descriptor));
                return;
            }
            WorkshopWorld.RequireEdit();
            RequireEditable(root);
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            WorkshopCommand.RequireFinite(descriptor.center, "collider center");
            var collider = ResolveCollider(root, descriptor) ??
                throw new InvalidOperationException("Выбранный collider исчез или изменил тип.");
            if (collider is MeshCollider)
                throw new InvalidOperationException("MeshCollider нельзя менять числовой оболочкой. Используйте существующий mesh либо явный primitive.");
            if (collider is BoxCollider)
                WorkshopScaleMath.RequirePositive(descriptor.size, "collider size");
            if (collider is SphereCollider && (!float.IsFinite(descriptor.radius) || descriptor.radius <= 0))
                throw new ArgumentException("Радиус сферы должен быть положительным.");
            if (collider is CapsuleCollider && (!float.IsFinite(descriptor.radius) || descriptor.radius <= 0 ||
                !float.IsFinite(descriptor.height) || descriptor.height < descriptor.radius * 2 || descriptor.direction is < 0 or > 2))
                throw new ArgumentException("Капсуле нужны положительные радиус/высота и ось X/Y/Z.");

            WorkshopJournal.Edit("Форма коллайдера", collider, () =>
            {
                collider.enabled = descriptor.enabled;
                collider.isTrigger = descriptor.trigger;
                if (collider is BoxCollider box)
                {
                    box.center = descriptor.center;
                    box.size = descriptor.size;
                }
                else if (collider is SphereCollider sphere)
                {
                    sphere.center = descriptor.center;
                    sphere.radius = descriptor.radius;
                }
                else if (collider is CapsuleCollider capsule)
                {
                    capsule.center = descriptor.center;
                    capsule.radius = descriptor.radius;
                    capsule.height = descriptor.height;
                    capsule.direction = descriptor.direction;
                }
            });
            MarkManualColliderProfile(root);
            Invalidate(root, true);
        }

        public static void ApplyColliderProposalProtected(GameObject root, Bounds proposal, bool confirmManualReplacement)
        {
            WorkshopWorld.RequireEdit();
            RequireEditable(root);
            WorkshopScaleMath.RequirePositive(proposal.size, "autofit size");
            WorkshopCommand.RequireFinite(proposal.center, "autofit center");
            var author = root.GetComponent<WorkshopObjectAuthoring>();
            if (author != null && author.manualColliders && !confirmManualReplacement)
                throw new InvalidOperationException("Manual collider защищён. Явно подтвердите замену перед Apply.");
            ApplyColliderProposal(root, proposal);
        }

        static void MarkManualColliderProfile(GameObject root)
        {
            var author = Author(root);
            WorkshopJournal.Edit("Защита ручного профиля", author, () =>
            {
                author.manualColliders = true;
                author.revision++;
            });
        }
    }
}
