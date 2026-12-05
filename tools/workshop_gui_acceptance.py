#!/usr/bin/env python3
"""Native IMGUI interaction checks through the already-running, explicitly selected Unity Editor.
No model/API calls, no Player build. Screenshot IDs must belong to the tested Unity process.
"""
import argparse, json, subprocess, time
from pathlib import Path
parser=argparse.ArgumentParser();parser.add_argument('--window',type=int,required=True);parser.add_argument('--scene-window',type=int,required=True);parser.add_argument('--output',default='artifacts/world-workshop/acceptance')
a=parser.parse_args();root=Path(__file__).resolve().parents[1];project=root/'UnityProject';out=root/a.output;screens=out/'screens';screens.mkdir(parents=True,exist_ok=True)
checks=[];calls=[]
def evaluate(code):
    process=subprocess.run(['unity','command','eval',code,'--project-path',str(project),'--format','json'],capture_output=True,text=True,timeout=60)
    reply=json.loads(process.stdout);data=reply.get('data',{}).get('result',{})
    calls.append({'code':code,'reply':reply})
    if process.returncode or not reply.get('success') or not data.get('success',True):raise RuntimeError(process.stdout+process.stderr)
    return str(data.get('result',''))
def check(name,passed,detail):
    checks.append({'name':name,'status':'PASS' if passed else 'FAIL','detail':detail});print(checks[-1],flush=True)
def shot(name,window=None):
    path=screens/(name+'.png');subprocess.run(['/usr/sbin/screencapture','-x','-o','-l',str(window or a.window),str(path)],check=True,timeout=10)
    if path.stat().st_size<1000:raise RuntimeError('Invalid screenshot '+str(path))
    return str(path.relative_to(root))
window='var w=UnityEngine.Resources.FindObjectsOfTypeAll<PolarityBrawl.Workshop.Editor.WorldWorkshopWindow>().Single(); '
def tab(index):
    code=window+'var r=PolarityBrawl.Workshop.Editor.WorkshopUIProbe.Screen["tabs"]; var p=new UnityEngine.Vector2(r.x+r.width*'+str(index+.5)+'f/6f,r.center.y)-w.position.position; w.Focus(); w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseDown,button=0,mousePosition=p}); w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseUp,button=0,mousePosition=p}); w.Repaint(); return new UnityEditor.SerializedObject(w).FindProperty("tab").intValue.ToString();'
    result=evaluate(code);time.sleep(.25);return result==str(index)
try:
    evaluate('UnityEngine.Debug.Log("WORKSHOP_UI_ACCEPTANCE_BEGIN"); PolarityBrawl.Workshop.Editor.WorkshopUIProbe.Enabled=true; return UnityEngine.Application.unityVersion;')
    for width in [740,620]:
        evaluate(window+f'w.position=new UnityEngine.Rect(762,60,{width},850); w.Repaint(); return w.position.ToString();');time.sleep(.6)
        for index,name in enumerate(['world','object','roads','animation','trials','changes']):
            if index==2:pre='var target=UnityEngine.Object.FindObjectsByType<PolarityBrawl.Runtime.Workshop.WorkshopRoadSegment>(UnityEngine.FindObjectsSortMode.None).First().gameObject;'
            elif index==3:pre='var target=UnityEngine.Object.FindObjectsByType<PolarityBrawl.Runtime.LivingTraffic.LivingTrafficAgent>(UnityEngine.FindObjectsSortMode.None).First(x=>x.Role==PolarityBrawl.Runtime.LivingTraffic.LivingTrafficRole.Person).gameObject;'
            else:pre='var target=UnityEngine.Object.FindObjectsByType<PolarityBrawl.Runtime.RuntimeCollectibleBody>(UnityEngine.FindObjectsSortMode.None).First(x=>x.name.Contains("Crate")).gameObject;'
            evaluate(pre+'UnityEditor.Selection.activeGameObject=target; return target.name;');time.sleep(.15)
            success=tab(index);path=shot(f'ui-{width}-{index}-{name}');check(f'Native tab click {name} at {width}px workspace',success,path)
            evaluate(window+'w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.ScrollWheel,mousePosition=new UnityEngine.Vector2(400,550),delta=new UnityEngine.Vector2(0,35)});w.Repaint();return "scroll event sent";');time.sleep(.2)
            shot(f'ui-{width}-{index}-{name}-lower')
            evaluate(window+'w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.ScrollWheel,mousePosition=new UnityEngine.Vector2(400,550),delta=new UnityEngine.Vector2(0,-100)});w.Repaint();return "scroll restored";');time.sleep(.2)
    evaluate(window+'w.position=new UnityEngine.Rect(762,60,740,850);w.Repaint();return "restored";');time.sleep(.3);tab(0)
    shot('ui-final-scene',a.scene_window)
    evaluate('UnityEngine.Debug.Log("WORKSHOP_UI_ACCEPTANCE_END");return "done";')
finally:
    (out/'gui-interaction-checks.json').write_text(json.dumps({'checks':checks,'calls':calls},ensure_ascii=False,indent=2))
raise SystemExit(1 if any(c['status']!='PASS' for c in checks) else 0)
