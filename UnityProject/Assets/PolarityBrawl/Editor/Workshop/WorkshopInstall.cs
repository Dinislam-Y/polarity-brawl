using System;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Core;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopInstall
    {
        public static RuntimeCollectibleBody Collectible(GameObject root)
        {
            WorkshopWorld.RequireEdit();WorkshopObjects.RequireEditable(root);
            if(root.GetComponentsInChildren<Rigidbody>(true).Any(rb=>rb.gameObject!=root))
                throw new InvalidOperationException("Объект содержит дочерние Rigidbody. Разделите его на самостоятельные предметы; автоматическое удаление физики запрещено.");
            if(root.GetComponentsInChildren<RuntimeCollectibleBody>(true).Any(b=>b.gameObject!=root))
                throw new InvalidOperationException("Это составной участок, а не один предмет.");
            var profile=WorkshopObjects.Author(root);
            var author=WorkshopObjects.Component<CollectibleAuthoring>(root);
            var rb=WorkshopObjects.Component<Rigidbody>(root);
            var bounds=WorkshopGeometry.Bounds(WorkshopGeometry.VisualVertices(root));
            if(author.definition==null)
            {
                var definition=ScriptableObject.CreateInstance<CollectibleDefinitionAsset>();definition.name=root.name+" Definition";
                definition.stableId="workshop-definition-"+Guid.NewGuid().ToString("N");
                definition.normalizedDimensions=WorkshopGeometry.WorldBounds(root).size;
                definition.mass=profile.referenceMass;definition.value=profile.referenceValueHalfUnits;
                definition.semanticRole="Workshop object";definition.placementClearanceRadius=new Vector2(definition.normalizedDimensions.x,definition.normalizedDimensions.z).magnitude*.5f;
                definition.requiredCaptureDiameter=Mathf.Max(definition.normalizedDimensions.x,definition.normalizedDimensions.z);
                Undo.RecordObject(author,"Описание предмета");author.definition=definition;
            }
            if(root.GetComponentsInChildren<Collider>(true).Length==0)
            {var box=Undo.AddComponent<BoxCollider>(root);box.center=bounds.center;box.size=Vector3.Max(bounds.size,Vector3.one*.01f);}
            foreach(var c in root.GetComponentsInChildren<MeshCollider>(true))
                if(!c.convex)throw new InvalidOperationException("Невыпуклая MeshCollider несовместима с динамическим предметом. Сначала задайте физическую оболочку.");
            rb.mass=author.definition.mass;rb.useGravity=true;rb.isKinematic=false;
            rb.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;rb.interpolation=RigidbodyInterpolation.Interpolate;
            var body=WorkshopObjects.Component<RuntimeCollectibleBody>(root);
            body.Configure("workshop-"+Guid.NewGuid().ToString("N"),CapturePolicy.PhysicalAperture,rb,author);
            WorkshopGeometry.EnsureCaptureLibrary(new[]{body});body.ValidateOrThrow();WorkshopWorld.RebuildRegistries(root.scene);
            WorkshopJournal.Note("Подготовлен игровой предмет: "+root.name);return body;
        }
    }
}
