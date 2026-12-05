#!/usr/bin/env python3
"""Separate Reload/Discard semantics through visible controls and guarded native dialogs."""
import time,json
import workshop_finish_ui as q
import workshop_finish_interactions as f
def data():
 return q.ev('var g='+q.NS+'WorkshopWorld.InScene<PolarityBrawl.Runtime.RuntimeCollectibleBody>(UnityEngine.SceneManagement.SceneManager.GetActiveScene()).Single(b=>b.name=="PB_GAME_BODY_Prop_Crate_Tier01");return g.Body.mass.ToString(System.Globalization.CultureInfo.InvariantCulture);')
f.setup(['PB_GAME_BODY_Prop_Crate_Tier01']);q.tab(1);mass=float(data())
path=q.ev('return UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;')
filehash=q.ev('return '+q.NS+'WorkshopPaths.FileHash('+json.dumps(path)+');')
q.field('mass',mass+1);q.tab(5);q.visible('Черновик сейчас');q.click('Черновик сейчас')
draft=q.ev('return '+q.NS+'WorkshopPaths.FileHash('+q.NS+'WorkshopDocument.DraftPath);')
q.confirm_click('Перечитать исходник — черновик оставить','Авточерновик останется',name='reload-keep-draft')
time.sleep(.5)
q.verdict('Reload restores saved authoring without deleting the recovery draft',abs(float(data())-mass)<.001 and q.ev('return '+q.NS+'WorkshopPaths.FileHash('+q.NS+'WorkshopDocument.DraftPath);')==draft,{'mass':data(),'draftHash':draft})
f.setup(['PB_GAME_BODY_Prop_Crate_Tier01']);q.tab(1);q.field('mass',mass+2);q.tab(5);q.visible('Черновик сейчас');q.click('Черновик сейчас')
q.confirm_click('Отбросить правки и текущий черновик','Отбросить правки и черновик?',name='discard-draft')
time.sleep(2.3)
exists=q.ev('return System.IO.File.Exists('+q.NS+'WorkshopDocument.DraftPath).ToString();')
q.verdict('Discard removes the recovery draft and unsaved changes, leaving source bytes unchanged',exists=='False' and abs(float(data())-mass)<.001 and q.ev('return '+q.NS+'WorkshopPaths.FileHash('+json.dumps(path)+');')==filehash,{'mass':data(),'draftExists':exists,'sourceHash':filehash})
f.setup(['PB_GAME_BODY_Prop_Crate_Tier01']);q.tab(1);q.field('mass',mass+3);q.click('↶ Отменить')
q.verdict('New authoring operations remain undoable after explicit discard/reload',abs(float(data())-mass)<.001,data())
q.shot('discard-and-new-undo')
