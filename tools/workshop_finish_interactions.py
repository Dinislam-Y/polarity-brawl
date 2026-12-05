#!/usr/bin/env python3
"""Native/IMGUI acceptance for group and diagnostic interactions, not business-method calls."""
import sys,time,json,math,subprocess
import workshop_finish_ui as q

def setup(names):
    code='var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();if(!s.path.Contains("/Workshop/UIAcceptance/"))throw new System.InvalidOperationException("QA fixture only");var bodies='+q.NS+'WorkshopWorld.InScene<PolarityBrawl.Runtime.RuntimeCollectibleBody>(s);var names=new string[]{'+','.join(json.dumps(x) for x in names)+'};UnityEditor.Selection.objects=names.Select(n=>(UnityEngine.Object)bodies.Single(b=>b.name==n).gameObject).ToArray();'+q.NS+'WorkshopUIProbe.Enabled=true;'+q.W+'w.Repaint();return string.Join(";",UnityEditor.Selection.objects.Select(o=>o.name));'
    return q.ev(code,'fixture UI selection')
def positions():
    s=q.ev('return string.Join(";",'+q.NS+'WorkshopWorld.SelectedRoots().OrderBy(g=>g.name).Select(g=>g.name+"="+g.transform.position.ToString("R")+"="+g.transform.eulerAngles.ToString("R")));')
    rows={}
    for line in s.split(';'):
        n,p,r=line.split('=');rows[n]=[tuple(float(v) for v in t.strip('()').split(',')) for t in [p,r]]
    return rows

def group():
    setup(['PB_GAME_BODY_Prop_Crate_Tier01','PB_GAME_BODY_Bench']);q.tab(1)
    before=positions();q.field('group-move',2,x=.32,y=.78);q.visible('Переместить группу');q.click('Переместить группу')
    moved=positions()
    q.verdict('Numeric group movement changes both selected roots, not only the active one',all(abs(moved[n][0][0]-p[0][0]-2)<.001 and abs(moved[n][0][1]-p[0][1])<.001 for n,p in before.items()),{'before':before,'after':moved})
    q.field('group-rotate',90,x=.62,y=.78);q.visible('Повернуть вокруг общего центра');q.click('Повернуть вокруг общего центра')
    rotated=positions();names=list(before)
    dist=lambda rows:sum((a-b)**2 for a,b in zip(rows[names[0]][0],rows[names[1]][0]))
    q.verdict('Group rotation retains mutual distance and moves around common pivot',abs(dist(rotated)-dist(moved))<.005 and rotated!=moved,{'before':moved,'after':rotated})
    q.shot('group-numeric-rotation');q.shot('group-rotation-scene',275683)
    q.click('↶ Отменить');undone=positions()
    q.verdict('One Undo restores the entire group rotation',all(all(abs(a-b)<.001 for a,b in zip(undone[n][0],moved[n][0])) for n in names),undone)
    q.click('↷ Повторить');redone=positions()
    q.verdict('One Redo restores the entire group rotation',all(all(abs(a-b)<.001 for a,b in zip(redone[n][0],rotated[n][0])) for n in names),redone)
    q.click('↶ Отменить');q.click('↶ Отменить')
    final=positions();q.verdict('Group Undo chain returns both positions to original',all(all(abs(a-b)<.001 for a,b in zip(final[n][0],before[n][0])) for n in names),final)

def diagnostics():
    setup(['Workshop Person']);q.tab(1)
    names=['Габариты','Коллайдеры','Capture','Опора','Кости','Центр масс','Контакты','Сечение','Отверстие','Бортик']
    fields=['visualLayer','colliderLayer','captureLayer','supportLayer','skeletonLayer','centreLayer','contactLayer','sectionLayer','openingLayer','rimLayer']
    def state():
        return q.ev(q.W+'var t=typeof('+q.NS+'WorldWorkshopWindow);var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;return string.Join(";",new string[]{'+','.join(json.dumps(x) for x in fields)+'}.Select(n=>t.GetField(n,flags).GetValue(w).ToString()));').split(';')
    before=state();counts=q.ev('var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();return '+q.NS+'WorkshopWorld.InScene<UnityEngine.Collider>(s).Length+"|"+s.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<UnityEngine.Transform>(true)).Count();')
    for i,name in enumerate(names):
        q.visible(name);q.click(name,.08);after=state()
        q.verdict('Diagnostic switch '+name+' responds independently',after[i]!=before[i],{'before':before[i],'after':after[i]})
    q.shot('diagnostic-switches');q.ev(q.V+'v.FrameSelected();v.Repaint();return "frame selected for screenshot";','working camera only');time.sleep(.4);q.shot('diagnostic-scene',275683)
    aftercounts=q.ev('var s=UnityEngine.SceneManagement.SceneManager.GetActiveScene();return '+q.NS+'WorkshopWorld.InScene<UnityEngine.Collider>(s).Length+"|"+s.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<UnityEngine.Transform>(true)).Count();')
    q.verdict('Toggling every diagnostic layer creates no scene objects or colliders',counts==aftercounts,counts+' -> '+aftercounts)
    for name in names:q.visible(name);q.click(name,.08)

def bone():
    setup(['Workshop Person']);q.tab(3);q.visible('Новый клип поз');q.click('Новый клип поз')
    q.ev(q.V+'var bone='+q.NS+'WorkshopAnimation.SelectedBone;v.LookAt(bone.position,bone.rotation,1.5f,true);v.Repaint();return bone.name+"|"+bone.localPosition.ToString("R");','working camera for bone inspection')
    initial=q.ev('return '+q.NS+'WorkshopAnimation.SelectedBone.localPosition.x.ToString(System.Globalization.CultureInfo.InvariantCulture);')
    base=float(initial)
    q.field('bone-position',base+.05,x=.32,y=.78)
    first=float(q.ev('return '+q.NS+'WorkshopAnimation.SelectedBone.localPosition.x.ToString(System.Globalization.CultureInfo.InvariantCulture);'))
    q.verdict('Bone position numeric input changes the actual selected bone',abs(first-base-.05)<.001,{'before':base,'after':first})
    q.visible('◆ Записать ключ кости');q.click('◆ Записать ключ кости')
    q.field('bone-time',.5);q.field('bone-position',base+.1,x=.32,y=.78);q.visible('◆ Записать ключ кости');q.click('◆ Записать ключ кости')
    q.field('bone-time',1);q.field('bone-position',base+.05,x=.32,y=.78);q.visible('◆ Записать ключ кости');q.click('◆ Записать ключ кости')
    times=q.ev('var clip='+q.NS+'WorkshopAnimation.WorkingClip;return string.Join(";",UnityEditor.AnimationUtility.GetCurveBindings(clip).SelectMany(b=>UnityEditor.AnimationUtility.GetEditorCurve(clip,b).keys).Select(k=>k.time).Distinct().OrderBy(t=>t));')
    q.verdict('Three real timeline key poses were created by editor controls',times=='0;0.5;1',times)
    q.shot('bone-numeric-keyframes');q.shot('bone-keyframe-scene',275683)
    print('HANDLE',q.ev('return '+q.NS+'WorkshopUIProbe.Screen["bone-x-handle"].ToString();'))

if __name__=='__main__':globals()[sys.argv[1]]()
