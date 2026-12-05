#!/usr/bin/env python3
"""Actual IMGUI/native user paths. Fixture setup and state inspection are labelled separately.
No external service, model, build or application-business-method substitute for tested controls.
"""
import json, subprocess, time, sys
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]; PROJECT=ROOT/'UnityProject'
OUT=Path((ROOT/'_agent/world-workshop/ACTIVE_FINISH_PATH.txt').read_text().strip())
W='var w=UnityEngine.Resources.FindObjectsOfTypeAll<PolarityBrawl.Workshop.Editor.WorldWorkshopWindow>().Single(); '
V='var v=UnityEngine.Resources.FindObjectsOfTypeAll<UnityEditor.SceneView>().Single(); '
NS='PolarityBrawl.Workshop.Editor.'
STATE=OUT/'ui-verdicts.json'
checks=json.loads(STATE.read_text())['checks'] if STATE.exists() else []
def ev(code,tag='inspection'):
    p=subprocess.run(['unity','command','eval',code,'--project-path',str(PROJECT),'--format','json'],text=True,capture_output=True,timeout=45)
    with (OUT/'ui-calls.jsonl').open('a') as f:f.write(json.dumps(dict(utc=time.time(),tag=tag,code=code,returncode=p.returncode,stdout=p.stdout,stderr=p.stderr),ensure_ascii=False)+'\n')
    j=json.loads(p.stdout);r=(j.get('data') or {}).get('result') or {}
    if p.returncode or not j.get('success') or not r.get('success',True):raise RuntimeError(p.stdout+p.stderr)
    return str(r.get('result',''))
def verdict(name,ok,detail):
    item=dict(name=name,status='PASS' if ok else 'FAIL',detail=detail,utc=time.time());checks.append(item)
    STATE.write_text(json.dumps(dict(checks=checks),ensure_ascii=False,indent=2));print(json.dumps(item,ensure_ascii=False),flush=True)
    if not ok:raise AssertionError(name+': '+str(detail))
def shot(name,window=276027):
    path=OUT/(name+'.png');title='Scene' if window==275683 else 'Мастерская мира';subprocess.run([str(OUT/'window-capture'),'69452',title,str(path)],check=True,timeout=12)
    if path.stat().st_size<1000:raise RuntimeError('Invalid screenshot')
    return str(path.relative_to(ROOT))
def click(key,x=.5,y=.5):
    code=W+'var r='+NS+'WorkshopUIProbe.Screen['+json.dumps(key)+'];var p=new UnityEngine.Vector2(r.x+r.width*'+str(x)+'f,r.y+r.height*'+str(y)+'f)-w.position.position;w.Focus();w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseDown,button=0,mousePosition=p});w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseUp,button=0,mousePosition=p});w.Repaint();return "clicked";'
    result=ev(code,'input: '+key);time.sleep(.25);return result
def paste(value):
    return ev(W+'string old=UnityEditor.EditorGUIUtility.systemCopyBuffer;try{UnityEditor.EditorGUIUtility.systemCopyBuffer='+json.dumps(str(value))+';w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.ExecuteCommand,commandName="SelectAll"});w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.ExecuteCommand,commandName="Paste"});w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.KeyDown,keyCode=UnityEngine.KeyCode.Return});w.Repaint();return "pasted";}finally{UnityEditor.EditorGUIUtility.systemCopyBuffer=old;}','input: text paste')
def scroll(delta):
    ev(W+'w.Focus();w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.ScrollWheel,mousePosition=new UnityEngine.Vector2(500,500),delta=new UnityEngine.Vector2(0,'+str(delta)+'f)});w.Repaint();return "scroll";','input: scroll');time.sleep(.2)
def tab(index):
    click('tabs',(index+.5)/6);scroll(-120)
    actual=ev(W+'return new UnityEditor.SerializedObject(w).FindProperty("tab").intValue.ToString();')
    if actual!=str(index):raise AssertionError('Tab click failed '+actual)
def visible(key):
    for _ in range(15):
        text=ev(W+'var r='+NS+'WorkshopUIProbe.Screen['+json.dumps(key)+'];return (r.center.y-w.position.y).ToString(System.Globalization.CultureInfo.InvariantCulture);')
        y=float(text)
        if 190<y<815:return
        scroll(10 if y>=815 else -10)
    raise RuntimeError('Control not visible '+key)
def field(key,value,x=.75,y=.5):
    visible(key);click(key,x,y);paste(value);time.sleep(.25)
def selected():
    return ev('var g=UnityEditor.Selection.activeGameObject;return g.name+"|"+g.transform.localScale.ToString("R")+"|"+g.GetComponent<UnityEngine.Rigidbody>()?.mass.ToString("R");')
def prep():
    code='if(UnityEditor.EditorApplication.isPlaying)throw new System.InvalidOperationException("Unexpected Play");'+NS+'WorkshopAnimation.StopPreview();var current=UnityEngine.SceneManagement.SceneManager.GetActiveScene();if(!current.path.Contains("/Workshop/UIAcceptance/"))throw new System.InvalidOperationException("Unexpected scene: "+current.path);var path='+NS+'WorkshopPaths.NewAsset("Assets/PolarityBrawl/Editor/Workshop/UIAcceptance","FinalOwnerPath",".unity");if(!UnityEditor.SceneManagement.EditorSceneManager.SaveScene(current,path,true))throw new System.IO.IOException("Fixture copy failed");UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path);'+NS+'WorkshopJournal.Clear();'+NS+'WorkshopDocument.Attach(UnityEngine.SceneManagement.SceneManager.GetActiveScene());'+NS+'WorkshopDocument.AcceptSavedSource(path);'+NS+'WorkshopUIProbe.Enabled=true;'+NS+'WorkshopNativeInputAudit.Enabled=true;var g='+NS+'WorkshopWorld.InScene<PolarityBrawl.Runtime.RuntimeCollectibleBody>(UnityEngine.SceneManagement.SceneManager.GetActiveScene()).First(b=>b.name.Contains("Crate"));UnityEditor.Selection.activeGameObject=g.gameObject;var w=UnityEngine.Resources.FindObjectsOfTypeAll<'+NS+'WorldWorkshopWindow>().Single();w.Repaint();return path;'
    path=ev(code,'fixture setup');(OUT/'owner-path-scene.txt').write_text(path);tab(1)
    verdict('Separate owner-path fixture prepared; production scene not replaced',path.startswith('Assets/PolarityBrawl/Editor/Workshop/UIAcceptance/'),path)
    print(ev(W+'return string.Join(";",'+NS+'WorkshopUIProbe.Screen.Select(p=>p.Key+"="+p.Value));'))
    shot('owner-path-object-before')
def numeric():
    tab(1)
    before=selected();base=float(ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.Rigidbody>().mass.ToString(System.Globalization.CultureInfo.InvariantCulture);'))
    old=float(ev('return UnityEditor.Selection.activeTransform.localScale.x.ToString(System.Globalization.CultureInfo.InvariantCulture);'))
    field('proportional-scale',old*1.25)
    mass=float(ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.Rigidbody>().mass.ToString(System.Globalization.CultureInfo.InvariantCulture);'))
    verdict('Numeric scale uses the actual object and volume-derived mass',abs(mass-base*1.25**3)<.005,before+' -> '+selected())
    current=selected();click('advanced',.15);time.sleep(.2);shot('owner-path-advanced')
    tab(0);tab(1);click('advanced',.15);time.sleep(.2)
    verdict('Advanced mode and tab switches preserve unsaved authoring',selected()==current,current+' -> '+selected())
    visible('Предложить подгонку');click('Предложить подгонку');visible('Отменить предложение');shot('owner-path-autofit-preview')
    shape=ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.BoxCollider>().size.ToString("R");')
    click('Отменить предложение');shape2=ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.BoxCollider>().size.ToString("R");')
    verdict('Autofit preview cancellation leaves collider unchanged',shape==shape2,shape+' -> '+shape2)
    field('collider-size',1.4,x=.62,y=.78)
    print('COLLIDER',ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.BoxCollider>().size.ToString("R");'))
    shot('owner-path-collider-edited');tab(5);shot('owner-path-diff')
def trial():
    tab(4);shot('owner-path-trial-settings')
    identity=ev('return UnityEditor.Selection.activeGameObject.GetComponent<PolarityBrawl.Runtime.RuntimeCollectibleBody>().StableInstanceId;')
    shape=ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.BoxCollider>().size.ToString("R");')
    click('Проверить сценарий')
    started=False;last=''
    for _ in range(60):
        time.sleep(1)
        last=ev('return UnityEditor.EditorApplication.isPlaying+"|"+'+NS+'WorkshopTrials.Running+"|"+'+NS+'WorkshopTrials.Results.Count;')
        if last.startswith('True|'):started=True
        if started and last.startswith('True|False|') and not last.endswith('|0'):break
    else:raise RuntimeError('Trial did not complete: '+last)
    ev(NS+'WorkshopUIProbe.Enabled=true;'+W+'w.Repaint();return "telemetry restored";','telemetry')
    time.sleep(.4)
    rows=json.loads(ev('return UnityEngine.JsonUtility.ToJson('+NS+'WorkshopTrials.Results.First());'))
    verdict('Trial button runs the edited object through real physics',rows.get('bodyId')==identity and rows.get('ticks',0)>0,rows)
    shot('owner-path-trial-results')
    click('■ Остановить');time.sleep(2)
    ev(NS+'WorkshopUIProbe.Enabled=true;'+W+'w.Repaint();return "telemetry restored";','telemetry');time.sleep(.3)
    after=ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.BoxCollider>().size.ToString("R");')
    verdict('Returning from trial preserves explicit collider edit',shape==after,shape+' -> '+after)
    tab(5);shot('owner-path-post-trial-diff')

def confirm_click(key,context,button='Применить',name='confirm'):
    visible(key)
    code=W+'var r='+NS+'WorkshopUIProbe.Screen['+json.dumps(key)+'];var p=r.center-w.position.position;w.Focus();w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseDown,button=0,mousePosition=p});w.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseUp,button=0,mousePosition=p});w.Repaint();return "clicked and dialog handled";'
    process=subprocess.Popen(['unity','command','eval',code,'--project-path',str(PROJECT),'--format','json'],stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True)
    time.sleep(1)
    inspect=subprocess.run([str(OUT/'ax-input'),'69452','inspect'],text=True,capture_output=True,timeout=10)
    (OUT/(name+'-dialog.json')).write_text(inspect.stdout)
    if context not in json.dumps(json.loads(inspect.stdout),ensure_ascii=False):
        raise RuntimeError('Expected dialog context missing; left unconfirmed: '+inspect.stdout[:1800])
    subprocess.run(['/usr/sbin/screencapture','-x',str(OUT/(name+'-dialog.png'))],check=True,timeout=10)
    pressed=subprocess.run([str(OUT/'ax-input'),'69452','press',context,button],text=True,capture_output=True,timeout=10)
    (OUT/(name+'-press.txt')).write_text(pressed.stdout+pressed.stderr)
    if pressed.returncode:raise RuntimeError(pressed.stderr)
    stdout,stderr=process.communicate(timeout=45)
    (OUT/(name+'-click.json')).write_text(stdout)
    reply=json.loads(stdout)
    if process.returncode or not reply.get('success') or not (reply.get('data') or {}).get('result',{}).get('success',True):raise RuntimeError(stdout+stderr)
    time.sleep(.6)

def save_instance():
    tab(5)
    path=ev('return UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;')
    oldhash=ev(NS+'WorkshopPaths.FileHash('+json.dumps(path)+').ToString();' if False else 'return '+NS+'WorkshopPaths.FileHash('+json.dumps(path)+');')
    oldshape=ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.BoxCollider>().size.ToString("R");')
    identity=ev('return UnityEditor.Selection.activeGameObject.GetComponent<PolarityBrawl.Runtime.RuntimeCollectibleBody>().StableInstanceId;')
    before=selected();shot('owner-path-save-diff')
    confirm_click('Сохранить выбранную цель',path,name='instance-save')
    afterhash=ev('return '+NS+'WorkshopPaths.FileHash('+json.dumps(path)+');')
    verdict('Instance Save requires actual path/diff confirmation and changes chosen scene file',oldhash!=afterhash,{'path':path,'before':oldhash,'after':afterhash})
    ev('var path='+json.dumps(path)+';UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path);var body='+NS+'WorkshopWorld.InScene<PolarityBrawl.Runtime.RuntimeCollectibleBody>(UnityEngine.SceneManagement.SceneManager.GetActiveScene()).Single(b=>b.StableInstanceId=='+json.dumps(identity)+');UnityEditor.Selection.activeGameObject=body.gameObject;return body.name;','reopen saved result for inspection')
    shape=ev('return UnityEditor.Selection.activeGameObject.GetComponent<UnityEngine.BoxCollider>().size.ToString("R");')
    verdict('Full object edit -> trial -> diff -> confirmed Save survives reopen',shape==oldshape and selected()==before,{'before':before,'after':selected(),'collider':shape,'scene':path})
    shot('owner-path-saved-reopened')

if __name__=='__main__':
    action=sys.argv[1] if len(sys.argv)>1 else 'prep'
    globals()[action]()
