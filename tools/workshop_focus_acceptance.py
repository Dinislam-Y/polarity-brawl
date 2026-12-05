#!/usr/bin/env python3
"""Normal keyboard/pointer gameplay input versus focused Workshop/SceneView controls."""
import json,subprocess,time
import workshop_finish_ui as q
native=q.ROOT/'_agent/world-workshop/evidence/20260917-final/native-input'
def key(code,seconds):
 p=subprocess.run([str(native),'69452','key',str(code),str(seconds)],text=True,capture_output=True,timeout=10)
 with (q.OUT/'focus-native-input.txt').open('a') as f:f.write(p.stdout+p.stderr)
 if p.returncode:raise RuntimeError(p.stderr)
def point():
 s=q.ev('var g='+q.NS+'WorkshopWorld.Session(UnityEngine.SceneManagement.SceneManager.GetActiveScene());return g.AperturePosition.ToString("R")+"|"+g.WorkshopFixedTickCount+"|"+UnityEditor.EditorWindow.focusedWindow?.GetType().Name+"|"+UnityEngine.Input.GetAxisRaw("Vertical");')
 p=s.split('|')[0];return tuple(float(x) for x in p.strip('()').split(',')),s
def distance(a,b):return sum((x-y)**2 for x,y in zip(a,b))**.5
q.tab(0);q.click('▶ Играть')
for _ in range(40):
 time.sleep(.5)
 if q.ev('return UnityEditor.EditorApplication.isPlaying.ToString();')=='True':break
else:raise RuntimeError('Play did not start')
q.ev(q.NS+'WorkshopUIProbe.Enabled=true;'+q.W+'w.Repaint();return "probe restored";','telemetry')
time.sleep(.4);q.tab(0);q.visible('catalogue-search');q.click('catalogue-search',.6);time.sleep(.2)
a,sa=point();key(13,.8);b,sb=point()
q.verdict('Typing W in focused Workshop search does not steer the actual aperture',distance(a,b)<.001,{'before':sa,'after':sb})
q.shot('focused-workshop-no-movement')
q.ev(q.V+'v.Focus();return "SceneView focused";','user focus');time.sleep(.2)
a,sa=point();key(13,.8);b,sb=point()
q.verdict('SceneView manipulation focus blocks ordinary gameplay movement',distance(a,b)<.001,{'before':sa,'after':sb})
q.ev('var t=typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView");var v=UnityEditor.EditorWindow.GetWindow(t);v.Show();v.position=new UnityEngine.Rect(12,61,740,831);v.Focus();return v.position.ToString();','open Game View user surface')
subprocess.run([str(native),'69452','move','1300','700'],check=True,capture_output=True,text=True,timeout=8)
q.ev('var t=typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView");var v=UnityEngine.Resources.FindObjectsOfTypeAll(t).Cast<UnityEditor.EditorWindow>().First();v.Focus();return "Game View focus";','user focus')
time.sleep(.4);a,sa=point();key(13,.8);b,sb=point()
q.verdict('The same native W key drives the normal game when Game View owns focus',distance(a,b)>.01,{'before':sa,'after':sb})
subprocess.run(['/usr/sbin/screencapture','-x',str(q.OUT/'normal-game-input-proof.png')],check=True,timeout=10)
q.ev(q.W+'w.Focus();w.Repaint();return "back to Workshop";','user focus');time.sleep(.3)
q.click('■ Остановить');time.sleep(2)
q.ev(q.NS+'WorkshopUIProbe.Enabled=true;'+q.W+'w.Repaint();var t=typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView");foreach(var v in UnityEngine.Resources.FindObjectsOfTypeAll(t).Cast<UnityEditor.EditorWindow>().ToArray())v.Close();return "closed Game View; Play="+UnityEditor.EditorApplication.isPlaying;','task view cleanup')
