#!/usr/bin/env python3
"""Native pointer placement, ghost cancel, grid/free and intentional overlap checks."""
import time,json,subprocess
import workshop_finish_ui as q
native=q.ROOT/'_agent/world-workshop/evidence/20260917-final/native-input'
def pointer(x,y,mode='click'):
    p=subprocess.run([str(native),'69452',mode,str(x),str(y),'--hardware'],text=True,capture_output=True,timeout=10)
    with (q.OUT/'placement-native-input.txt').open('a') as f:f.write(p.stdout+p.stderr)
    if p.returncode:raise RuntimeError(p.stderr)
    time.sleep(.35)
def probe(x,z):
    code=q.V+'System.Action<UnityEditor.SceneView> handler=null;handler=view=>{if(UnityEngine.Event.current.type!=UnityEngine.EventType.Repaint)return;var p=UnityEditor.HandleUtility.WorldToGUIPoint(new UnityEngine.Vector3('+str(x)+'f,.12f,'+str(z)+'f));UnityEditor.SessionState.SetFloat("Workshop.Point.X",p.x);UnityEditor.SessionState.SetFloat("Workshop.Point.Y",p.y);UnityEditor.SceneView.duringSceneGui-=handler;};UnityEditor.SceneView.duringSceneGui+=handler;v.Repaint();return "read-only projection requested";'
    q.ev(code,'read-only Scene GUI projection');time.sleep(.2)
    text=q.ev('return (UnityEditor.SessionState.GetFloat("Workshop.Point.X",0)+'+q.NS+'WorkshopNativeInputAudit.SceneInputOrigin.x).ToString(System.Globalization.CultureInfo.InvariantCulture)+"|"+(UnityEditor.SessionState.GetFloat("Workshop.Point.Y",0)+'+q.NS+'WorkshopNativeInputAudit.SceneInputOrigin.y).ToString(System.Globalization.CultureInfo.InvariantCulture);')
    return tuple(map(float,text.split('|')))
def ids():return set(q.ev('return string.Join(";",'+q.NS+'WorkshopWorld.InScene<PolarityBrawl.Runtime.RuntimeCollectibleBody>(UnityEngine.SceneManagement.SceneManager.GetActiveScene()).Select(b=>b.StableInstanceId));').split(';'))
def pos():return tuple(float(v) for v in q.ev('return UnityEditor.Selection.activeTransform.position.ToString("R");').strip('()').split(','))
q.tab(0);q.field('catalogue-search','Crate',x=.5);time.sleep(.3)
guid=q.ev('return UnityEditor.AssetDatabase.AssetPathToGUID("Assets/PolarityBrawl/Prefabs/Gameplay/PB_GAME_BODY_Prop_Crate_Tier01.prefab");')
q.visible('card:'+guid);q.click('card:'+guid)
q.ev(q.NS+'WorkshopNativeInputAudit.Enabled=true;'+q.V+'v.Focus();v.SendEvent(new UnityEngine.Event{type=UnityEngine.EventType.MouseMove,mousePosition=new UnityEngine.Vector2(250,300)});return "native pointer origin observed";','input hover')
initial=ids();p=probe(-9.37,8.29);pointer(*p,mode='move');q.shot('grid-placement-ghost',275683)
subprocess.run([str(native),'69452','key','53','.1'],check=True,capture_output=True,text=True,timeout=6)
q.verdict('Escape cancels the visual placement ghost without creating a scene object',ids()==initial,{'before':len(initial),'after':len(ids())})
q.click('card:'+guid)
grid=q.ev(q.W+'return new UnityEditor.SerializedObject(w).FindProperty("grid").boolValue.ToString();')
if grid!='True':q.visible('grid-enabled');q.click('grid-enabled',.08)
pointer(*p);first=pos();aftergrid=ids()
q.verdict('Native grid placement snaps X/Z and registers exactly one object',len(aftergrid-initial)==1 and abs(first[0]-round(first[0]))<.001 and abs(first[2]-round(first[2]))<.001,{'position':first,'new':list(aftergrid-initial)})
q.visible('grid-enabled');q.click('grid-enabled',.08);p2=probe(-10.37,9.29);pointer(*p2);second=pos();afterfree=ids()
q.verdict('Native free placement preserves fractional X/Z rather than snapping',len(afterfree-aftergrid)==1 and abs(second[0]-round(second[0]))>.05 and abs(second[2]-round(second[2]))>.05,{'position':second,'new':list(afterfree-aftergrid)})
# The second click intentionally overlaps the just-created free-position instance.
pointer(*p2)
ax=subprocess.run([str(q.OUT/'ax-input'),'69452','inspect'],capture_output=True,text=True,timeout=10)
(q.OUT/'placement-overlap-dialog.json').write_text(ax.stdout)
context='Пересечение объектов'
if context not in json.dumps(json.loads(ax.stdout),ensure_ascii=False):raise RuntimeError('Expected overlap prompt missing')
subprocess.run(['/usr/sbin/screencapture','-x',str(q.OUT/'placement-overlap-dialog.png')],check=True,timeout=10)
subprocess.run([str(q.OUT/'ax-input'),'69452','press',context,'Отмена'],check=True,text=True,capture_output=True,timeout=10)
q.verdict('Cancelling overlap confirmation rejects the placement without partial scene changes',ids()==afterfree,{'count':len(ids())})
pointer(*p2);subprocess.run([str(q.OUT/'ax-input'),'69452','press',context,'Применить'],check=True,text=True,capture_output=True,timeout=10)
q.verdict('Intentional overlap is possible only after explicit native confirmation',len(ids()-afterfree)==1,{'before':len(afterfree),'after':len(ids())})
q.shot('placement-confirmed-overlap',275683)
subprocess.run([str(native),'69452','key','53','.1'],check=True,capture_output=True,text=True,timeout=6)
for _ in range(3):q.click('↶ Отменить')
q.verdict('Undo removes three placements and restores the original registered body IDs',ids()==initial,{'before':len(initial),'after':len(ids())})
