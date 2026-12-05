using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using PolarityBrawl.Workshop.Editor;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>Task-owned, Editor-only M5 evidence entry points.</summary>
    public static class MapEditorAdminM5EvidenceRunner
    {
        const string DefaultSource = "Assets/PolarityBrawl/Scenes/CityMaps/CityDowntown.unity";

        public static void CaptureProductionInventory()
        {
            try
            {
                string source = Environment.GetEnvironmentVariable("PB_M5_SOURCE");
                if (string.IsNullOrWhiteSpace(source)) source = DefaultSource;
                var scene = EditorSceneManager.OpenScene(source, OpenSceneMode.Single);
                string hash = WorkshopPaths.FileHash(source);
                var catalogue = MapEditorAdminM5SourceScanner.Capture(scene, source, hash,
                    MapEditorAdminM4Workspace.WorkingScenePath);
                string output = EvidencePath("inventory", "city-downtown-m5-catalogue.json");
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, JsonUtility.ToJson(catalogue, true));
                Debug.Log($"M5_INVENTORY_WRITTEN {output} objects={catalogue.objects.Count}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(2);
            }
        }

        public static string ClickButton(string objectName)
        {
            var scene=SceneManager.GetActiveScene();
            var button=Resources.FindObjectsOfTypeAll<Button>()
                .FirstOrDefault(x=>x.gameObject.scene==scene&&x.gameObject.name==objectName);
            if(button==null) throw new InvalidOperationException($"M5 evidence button missing: {objectName}");
            if(!button.gameObject.activeInHierarchy||!button.interactable)
                throw new InvalidOperationException($"M5 evidence button unavailable: {objectName}");
            var eventSystem=EventSystem.current;
            if(eventSystem==null) throw new InvalidOperationException("M5 evidence EventSystem missing");
            var pointer=new PointerEventData(eventSystem)
            {
                button=PointerEventData.InputButton.Left,
                position=RectTransformUtility.WorldToScreenPoint(null,
                    button.transform.TransformPoint(((RectTransform)button.transform).rect.center))
            };
            ExecuteEvents.Execute(button.gameObject,pointer,ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(button.gameObject,pointer,ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button.gameObject,pointer,ExecuteEvents.pointerClickHandler);
            return $"clicked:{objectName}";
        }

        public static string CommitInput(string objectName,string value)
        {
            var scene=SceneManager.GetActiveScene();
            var input=Resources.FindObjectsOfTypeAll<TMP_InputField>()
                .FirstOrDefault(x=>x.gameObject.scene==scene&&x.gameObject.name==objectName);
            if(input==null) throw new InvalidOperationException($"M5 evidence input missing: {objectName}");
            if(!input.gameObject.activeInHierarchy||!input.interactable)
                throw new InvalidOperationException($"M5 evidence input unavailable: {objectName}");
            var eventSystem=EventSystem.current;
            if(eventSystem==null) throw new InvalidOperationException("M5 evidence EventSystem missing");
            var data=new BaseEventData(eventSystem);
            ExecuteEvents.Execute(input.gameObject,data,ExecuteEvents.selectHandler);
            input.text=value;
            // Programmatic deselection alone does not ask TMP_InputField to emit onEndEdit.
            // Invoke the control event itself so evidence automation follows the same bound UI path
            // as Enter/focus-loss, without calling the M5 controller directly.
            input.onEndEdit.Invoke(value);
            ExecuteEvents.Execute(input.gameObject,data,ExecuteEvents.deselectHandler);
            return $"input:{objectName}={value}";
        }

        public static string DragMapFromCurrentHandle(float deltaX, float deltaY)
        {
            var surface = GameObject.Find("Map Input") ??
                          throw new InvalidOperationException("M5 evidence Map Input missing");
            var eventSystem = EventSystem.current ??
                              throw new InvalidOperationException("M5 evidence EventSystem missing");
            var camera = Camera.main ?? throw new InvalidOperationException("M5 evidence camera missing");
            Vector3 world;
            if (MapEditorAdminM5Controller.plan?.tab == MapAdminM5Tab.Bones)
            {
                var bone = MapEditorAdminM5Controller.SelectedBone ??
                           throw new InvalidOperationException("M5 evidence selected bone missing");
                world = bone.position;
            }
            else
            {
                var target = MapEditorAdminM5Controller.target ??
                             throw new InvalidOperationException("M5 evidence target missing");
                var draft = MapEditorAdminM5Controller.plan?.colliderDraft ??
                            throw new InvalidOperationException("M5 evidence collider draft missing");
                world = target.transform.TransformPoint(draft.center);
            }

            Vector2 start = camera.WorldToScreenPoint(world);
            var pointer = new PointerEventData(eventSystem)
            {
                button = PointerEventData.InputButton.Left,
                position = start,
                pressPosition = start,
                delta = Vector2.zero
            };
            ExecuteEvents.Execute(surface, pointer, ExecuteEvents.pointerDownHandler);
            pointer.delta = new Vector2(deltaX, deltaY);
            pointer.position = start + pointer.delta;
            ExecuteEvents.Execute(surface, pointer, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(surface, pointer, ExecuteEvents.pointerUpHandler);
            return $"drag:{start}->{pointer.position}";
        }

        public static string CaptureComposite(string folder, string file, int width = 1802, int height = 810)
        {
            var scene = SceneManager.GetActiveScene();
            var canvas = Resources.FindObjectsOfTypeAll<Canvas>()
                .FirstOrDefault(x => x.gameObject.scene == scene && x.name == "Visual Admin Canvas") ??
                         throw new InvalidOperationException("M5 evidence Visual Admin Canvas missing");
            var camera = Camera.main ?? throw new InvalidOperationException("M5 evidence camera missing");
            var oldMode = canvas.renderMode;
            var oldCamera = canvas.worldCamera;
            float oldPlane = canvas.planeDistance;
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D texture = null;
            try
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1f;
                MapEditorAdminM5Controller.ApplyResponsiveLayoutForViewport(width);
                Canvas.ForceUpdateCanvases();
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                string output = EvidencePath(folder, file);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllBytes(output, ImageConversion.EncodeToPNG(texture));
                return output;
            }
            finally
            {
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
                camera.targetTexture = oldTarget;
                canvas.renderMode = oldMode;
                canvas.worldCamera = oldCamera;
                canvas.planeDistance = oldPlane;
                RenderTexture.active = oldActive;
                RenderTexture.ReleaseTemporary(rt);
                MapEditorAdminM5Controller.RestoreResponsiveLayout();
                Canvas.ForceUpdateCanvases();
            }
        }

        static string EvidencePath(string folder, string file)
        {
            string overrideRoot = Environment.GetEnvironmentVariable("PB_M5_EVIDENCE_ROOT");
            if (!string.IsNullOrWhiteSpace(overrideRoot))
                return Path.Combine(overrideRoot, folder, file);
            string worktree = Directory.GetParent(Directory.GetParent(Application.dataPath)!.FullName)!.FullName;
            return Path.Combine(worktree, "_agent", "m5-physics-animation-trials-20260920", "evidence", folder, file);
        }
    }
}
