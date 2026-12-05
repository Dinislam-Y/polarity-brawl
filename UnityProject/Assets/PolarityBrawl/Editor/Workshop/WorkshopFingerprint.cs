using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;
namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopFingerprint
    {
        static readonly Regex Instance=new("\"instanceID\"\\s*:\\s*(-?[0-9]+)",RegexOptions.Compiled);
        public static string ForObject(GameObject root)
        {
            if(root==null)return "missing";
            var seen=new Dictionary<Object,string>();var text=new StringBuilder();
            foreach(var node in root.GetComponentsInChildren<Transform>(true))
            {
                text.Append(WorkshopJournal.PathFrom(root.transform,node)).Append('|').Append(node.name).Append('|').Append(node.gameObject.activeSelf);
                foreach(var component in node.GetComponents<Component>())
                    if(component==null)text.Append("MISSING");else text.Append(component.GetType().FullName).Append(Canonical(component));
            }
            return WorkshopPaths.Hash(text.ToString());
            string Reference(Object value)
            {
                if(value==null)return "null";
                var transform=value is Component c?c.transform:value is GameObject g?g.transform:null;
                if(transform!=null&&transform.IsChildOf(root.transform))
                    return "local:"+WorkshopJournal.PathFrom(root.transform,transform)+":"+value.GetType().FullName+
                        (value is Component component?":"+Array.IndexOf(component.GetComponents(component.GetType()),component):"");
                string path=AssetDatabase.GetAssetPath(value);
                if(!string.IsNullOrEmpty(path)&&!path.EndsWith(".unity",StringComparison.Ordinal)&&
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value,out string guid,out long fileId))
                    return "asset:"+guid+":"+fileId+":"+AssetDatabase.GetAssetDependencyHash(path);
                if(transform!=null)
                {
                    var body=transform.GetComponentInParent<PolarityBrawl.Runtime.RuntimeCollectibleBody>();
                    return body!=null?"body:"+body.StableInstanceId+":"+value.GetType().FullName:
                        "scene:"+WorkshopClone.LocalIdentity(GlobalObjectId.GetGlobalObjectIdSlow(value));
                }
                if(seen.TryGetValue(value,out var prior))return prior;
                string token="inline:"+seen.Count+":"+value.GetType().FullName;seen.Add(value,token);
                return token+Canonical(value);
            }
            string Canonical(Object value)
            {
                string json=EditorJsonUtility.ToJson(value);
                return Instance.Replace(json,m=>{
                    int id=int.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
                    Object reference=id==0?null:EditorUtility.InstanceIDToObject(id);
                    return "\"reference\":"+JsonUtility.ToJson(new RefText{text=Reference(reference)});
                });
            }
        }
        [Serializable] sealed class RefText{public string text;}
    }
}
