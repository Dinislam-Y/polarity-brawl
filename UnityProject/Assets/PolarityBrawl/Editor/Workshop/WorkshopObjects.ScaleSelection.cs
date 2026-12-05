using System;
using PolarityBrawl.Authoring;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopObjects
    {
        public static void ScaleSelection(GameObject[] roots,Vector3 pivot,Quaternion axes,Vector3 ratio)
        {
            WorkshopScaleMath.RequirePositive(ratio,"group ratio");
            WorkshopCommand.RequireFinite(pivot,"group pivot");
            foreach(var root in roots){WorkshopWorld.RequireContent(root);RequireEditable(root);}
            WorkshopCommand.Run("Размер выделения",()=>{
                var inverse=Quaternion.Inverse(axes);
                foreach(var root in roots)
                {
                    var position=pivot+axes*Vector3.Scale(inverse*(root.transform.position-pivot),ratio);
                    SetScale(root,Vector3.Scale(root.transform.localScale,ratio));
                    WorkshopJournal.Edit("Положение в масштабируемой группе",root.transform,()=>root.transform.position=position);
                }
                RefreshSelection(roots);
            });
        }
    }
}
