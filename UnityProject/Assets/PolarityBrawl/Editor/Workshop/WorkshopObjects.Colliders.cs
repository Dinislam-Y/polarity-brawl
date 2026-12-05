using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopObjects
    {
        public static void RemoveCollider(GameObject root,Collider collider)
        {
            WorkshopWorld.RequireEdit();RequireEditable(root);
            if(collider==null||!collider.transform.IsChildOf(root.transform))throw new InvalidOperationException("Выберите оболочку этого предмета.");
            if(WorkshopCopyAuthored.ReferencedBy(root,collider).Any())throw new InvalidOperationException("Оболочка используется игровым компонентом. Сначала измените связь или форму.");
            WorkshopCommand.Run("Удалить оболочку",()=>{
                Undo.DestroyObjectImmediate(collider);var author=Author(root);
                WorkshopJournal.Edit("Ручной профиль оболочек",author,()=>{author.manualColliders=true;author.revision++;});
                Invalidate(root);WorkshopJournal.Note("Удалена оболочка");
            });
        }
    }
}
