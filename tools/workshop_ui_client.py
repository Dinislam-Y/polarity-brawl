import json, subprocess, time
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
PROJECT=ROOT/'UnityProject'
WINDOW='var w=UnityEngine.Resources.FindObjectsOfTypeAll<PolarityBrawl.Workshop.Editor.WorldWorkshopWindow>().Single(); '
def evaluate(code):
    p=subprocess.run(['unity','command','eval',code,'--project-path',str(PROJECT),'--format','json'],capture_output=True,text=True,timeout=60)
    response=json.loads(p.stdout);result=(response.get('data') or {}).get('result') or {}
    if p.returncode or not response.get('success') or not result.get('success',True):raise RuntimeError(p.stdout+p.stderr)
    return str(result.get('result',''))
def click(key,x=.5,y=.5,scene=False):
    find='var w=UnityEngine.Resources.FindObjectsOfTypeAll<UnityEditor.SceneView>().First(); ' if scene else WINDOW
    code=find+'var r=PolarityBrawl.Workshop.Editor.WorkshopUIProbe.Screen['+json.dumps(key)+']; var p=new UnityEngine.Vector2(r.x+r.width*'+str(x)+'f,r.y+r.height*'+str(y)+'f)-w.position.position; w.Focus(); w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseDown,button=0,mousePosition=p}); w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseUp,button=0,mousePosition=p}); w.Repaint(); return "clicked";'
    result=evaluate(code);time.sleep(.2);return result
def paste(text):
    return evaluate(WINDOW+'string old=UnityEditor.EditorGUIUtility.systemCopyBuffer; try{UnityEditor.EditorGUIUtility.systemCopyBuffer='+json.dumps(text)+';w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.ExecuteCommand,commandName="SelectAll"});w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.ExecuteCommand,commandName="Paste"});w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.KeyDown,keyCode=UnityEngine.KeyCode.Return});return "pasted";}finally{UnityEditor.EditorGUIUtility.systemCopyBuffer=old;}')
def ensure_visible(key):
    for _ in range(12):
        location=evaluate(WINDOW+'var r=PolarityBrawl.Workshop.Editor.WorkshopUIProbe.Screen['+json.dumps(key)+'];return (r.center.y-(w.position.y+200)).ToString(System.Globalization.CultureInfo.InvariantCulture)+","+(r.center.y-(w.position.y+w.position.height-35)).ToString(System.Globalization.CultureInfo.InvariantCulture);')
        top,bottom=map(float,location.split(','))
        if top>=0 and bottom<=0:return
        delta=15 if bottom>0 else -15
        evaluate(WINDOW+f'w.SendEvent(new UnityEngine.Event{{type=UnityEngine.EventType.ScrollWheel,mousePosition=new UnityEngine.Vector2(400,500),delta=new UnityEngine.Vector2(0,{delta})}});w.Repaint();return "scroll";');time.sleep(.2)
    raise RuntimeError('Control not visible: '+key)
