using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopVisualEvidence
    {
        [Serializable] sealed class Manifest {public string scene;}
        public static void OpenDemo()
        {
            string starter=Path.Combine(WorkshopPaths.EvidenceRoot,"acceptance/starter-scene.txt");
            string report=Path.Combine(WorkshopPaths.EvidenceRoot,"integration-checks.json");
            var manifest=File.Exists(starter)?new Manifest{scene=File.ReadAllText(starter).Trim()}:JsonUtility.FromJson<Manifest>(File.ReadAllText(report));
            if(manifest==null||string.IsNullOrEmpty(manifest.scene))throw new InvalidOperationException("Нет проверенной демонстрационной карты.");
            WorkshopJournal.Clear();EditorSceneManager.OpenScene(manifest.scene);
            var target=UnityEngine.Object.FindObjectsByType<RuntimeCollectibleBody>(FindObjectsSortMode.None).FirstOrDefault(b=>b.name.Contains("Crate"));
            if(target!=null)Selection.activeGameObject=target.gameObject;
            WorldWorkshopWindow.Open();var window=Resources.FindObjectsOfTypeAll<WorldWorkshopWindow>().First();
            window.position=new Rect(762,60,740,850);
            var view=ScriptableObject.CreateInstance<SceneView>();view.titleContent=new GUIContent("Карта — Мастерская");view.Show();view.position=new Rect(10,60,740,850);
            view.LookAt(new Vector3(0,.12f,-5),Quaternion.Euler(55,0,0),16,true);
            var settings=new SerializedObject(window);settings.FindProperty("query").stringValue="";settings.ApplyModifiedPropertiesWithoutUndo();
            WorkshopCatalogue.instance.Rescan();
            view.Focus();window.Focus();view.Repaint();window.Repaint();
            EditorApplication.delayCall+=()=>Debug.Log("WORKSHOP_VISUAL_READY "+manifest.scene);
        }
    }
}
