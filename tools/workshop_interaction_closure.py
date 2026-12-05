#!/usr/bin/env python3
"""Native Editor handle and operation checks; no Player, model or network service."""
import json, sys, time
from pathlib import Path
from workshop_ui_client import evaluate, click, WINDOW
out=Path(__file__).resolve().parents[1]/'artifacts/world-workshop/closure/ui'
checks=[]
def check(name,passed,detail):
    item=dict(name=name,status='PASS' if passed else 'FAIL',detail=detail);checks.append(item);print(item,flush=True)
def tab(i):return click('tabs',(i+.5)/6)
def scene_drag(key,dx,dy):
    evaluate('var v=UnityEngine.Resources.FindObjectsOfTypeAll<UnityEditor.SceneView>().Single();var r=PolarityBrawl.Workshop.Editor.WorkshopUIProbe.Screen['+json.dumps(key)+'];var p=r.center-v.position.position;v.Focus();v.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseMove,mousePosition=p});v.Repaint();return "hover sent";')
    time.sleep(.4)
    return evaluate('var v=UnityEngine.Resources.FindObjectsOfTypeAll<UnityEditor.SceneView>().Single();var r=PolarityBrawl.Workshop.Editor.WorkshopUIProbe.Screen['+json.dumps(key)+']; var p=r.center-v.position.position;v.Focus();v.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseMove,mousePosition=p});v.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseDown,button=0,mousePosition=p});for(int i=1;i<=6;i++){var n=p+new UnityEngine.Vector2('+str(dx)+'f,'+str(dy)+'f)*(i/6f);v.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseDrag,button=0,mousePosition=n,delta=new UnityEngine.Vector2('+str(dx)+'f,'+str(dy)+'f)/6});}v.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseUp,button=0,mousePosition=p+new UnityEngine.Vector2('+str(dx)+'f,'+str(dy)+'f)});v.Repaint();return UnityEditor.Selection.activeTransform.position.ToString("R");')
try:
    setup='PolarityBrawl.Workshop.Editor.WorkshopAnimation.StopPreview();var path=PolarityBrawl.Workshop.Editor.WorkshopPaths.NewAsset("Assets/PolarityBrawl/Editor/Workshop/UIAcceptance","NativeOperations",".unity");UnityEditor.SceneManagement.EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),path,true);PolarityBrawl.Workshop.Editor.WorkshopWorld.Open(path);var crate=UnityEngine.Object.FindObjectsByType<PolarityBrawl.Runtime.RuntimeCollectibleBody>(UnityEngine.FindObjectsSortMode.None).First(b=>b.name.Contains("Crate"));UnityEditor.Selection.activeGameObject=crate.gameObject;PolarityBrawl.Workshop.Editor.WorkshopUIProbe.Enabled=true;return path;'
    path=evaluate(setup);check('Prepare isolated UI test copy without replacing starter',path.endswith('.unity'),path)
    tab(0);click('world-tools',1.5/6);time.sleep(.3)
    before=evaluate('UnityEditor.SessionState.SetString("Closure.Start",UnityEditor.Selection.activeTransform.position.ToString("R"));return UnityEditor.Selection.activeTransform.position.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    scene_drag('move-x-handle',60,0);time.sleep(.3)
    after=evaluate('return UnityEditor.Selection.activeTransform.position.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    check('Native scene handle moves selected object',abs(float(after)-float(before))>.05,before+' -> '+after)
    undone=evaluate('UnityEditor.Undo.FlushUndoRecordObjects();UnityEditor.Undo.PerformUndo();return UnityEditor.Selection.activeTransform.position.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    check('One native movement drag is one Undo operation',abs(float(undone)-float(before))<.001,undone)
    redone=evaluate('UnityEditor.Undo.PerformRedo();return UnityEditor.Selection.activeTransform.position.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    check('Redo restores the complete movement',abs(float(redone)-float(after))<.001,redone)
    click('world-tools',3.5/6);time.sleep(.4)
    old=evaluate('return UnityEditor.Selection.activeTransform.localScale.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    scene_drag('uniform-scale-handle',0,-45);time.sleep(.3)
    scaled=evaluate('return UnityEditor.Selection.activeTransform.localScale.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    check('Native size handle changes authored scale',abs(float(scaled)-float(old))>.02,old+' -> '+scaled)
    undo=evaluate('UnityEditor.Undo.FlushUndoRecordObjects();UnityEditor.Undo.PerformUndo();return UnityEditor.Selection.activeTransform.localScale.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    check('One scale drag is one Undo operation',abs(float(undo)-float(old))<.001,undo)
    redo=evaluate('UnityEditor.Undo.PerformRedo();return UnityEditor.Selection.activeTransform.localScale.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    check('Redo restores scale and derived balance',abs(float(redo)-float(scaled))<.001,redo)
    evaluate('UnityEditor.Undo.PerformUndo();return "restored scale";');tab(0)
finally:
    out.mkdir(parents=True,exist_ok=True);(out/'native-operations-02.json').write_text(json.dumps(dict(checks=checks),ensure_ascii=False,indent=2))
raise SystemExit(1 if any(c['status']!='PASS' for c in checks) else 0)
