using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        PolarityArenaSession inputSession;
        void UpdateInputOwnership()
        {
            bool need=EditorApplication.isPlaying&&!WorkshopTrials.Running&&(focusedWindow==this||focusedWindow is SceneView);
            var game=need?WorkshopWorld.Session(SceneManager.GetActiveScene()):null;
            if(inputSession!=null&&inputSession!=game)ReleaseInput();
            if(game==null)return;
            inputSession=game;inputSession.SetMoveIntentOverride(Vector2.zero);
        }
        void ReleaseInput()
        {
            if(inputSession!=null&&!WorkshopTrials.Running)inputSession.ClearMoveIntentOverride();
            inputSession=null;
        }
        void OnLostFocus()=>ReleaseInput();
    }
}
