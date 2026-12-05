using System;
using System.IO;
using System.Linq;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public static class WorkshopTemplate
    {
        public static string Save(GameObject source,string path)
        {
            WorkshopWorld.RequireEdit();WorkshopWorld.RequireContent(source);WorkshopPaths.RequireAssetPath(path,".prefab");
            if(File.Exists(path))throw new IOException("Выберите новое имя шаблона.");
            WorkshopAnimation.StopPreview();var stage=EditorSceneManager.NewPreviewScene();
            try
            {
                var copy=WorkshopClone.Copy(new[]{source},stage,null,null,true).roots[0];
                copy.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                copy.transform.localScale=WorkshopScaleMath.OrthogonalWorldScale(source.transform);
                foreach(var body in copy.GetComponentsInChildren<RuntimeCollectibleBody>(true))body.ValidateOrThrow();
                using var resources=new WorkshopAssetPromotion(copy);
                WorkshopPaths.EnsureFolder(Path.GetDirectoryName(path));
                PrefabUtility.SaveAsPrefabAsset(copy,path,out bool success);
                if(!success)throw new IOException("Не удалось сохранить шаблон.");
                resources.Commit();WorkshopDocument.TrackSource(path);WorkshopCatalogue.instance.Rescan();
                WorkshopJournal.Note("Создан новый шаблон без изменения исходных ассетов: "+path);return path;
            }
            finally{EditorSceneManager.ClosePreviewScene(stage);}
        }
        public static void SaveSelection()
        {
            var source=WorkshopObjects.Root(Selection.activeGameObject);
            if(source==null)throw new InvalidOperationException("Выберите предмет сцены.");
            string path=EditorUtility.SaveFilePanelInProject("Предмет в каталог",source.name,"prefab","Создаётся новый самостоятельный шаблон.",WorkshopPaths.AssetRoot);
            if(!string.IsNullOrEmpty(path))Save(source,path);
        }
    }
}
