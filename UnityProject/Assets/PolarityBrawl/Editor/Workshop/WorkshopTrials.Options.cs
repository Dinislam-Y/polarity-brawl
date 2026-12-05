using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopTrials
    {
        static bool[] selectedScenarios;
        static bool customOpening;
        static float opening=3,limit=8;
        static int seed=1729;
        static readonly List<WorkshopTrialResult> previousResults=new();
        static string[] SelectedScenarios()
        {
            selectedScenarios??=Enumerable.Repeat(true,Scenarios.Length).ToArray();
            var chosen=Scenarios.Where((s,i)=>selectedScenarios[i]).ToArray();
            if(chosen.Length==0)throw new InvalidOperationException("Выберите хотя бы один сценарий пакета.");
            return chosen;
        }
        static void DrawOptions(Action<Action> execute)
        {
            selectedScenarios??=Enumerable.Repeat(true,Scenarios.Length).ToArray();
            EditorGUILayout.LabelField("СОСТАВ ПАКЕТА",EditorStyles.boldLabel);
            for(int i=0;i<Scenarios.Length;i++)selectedScenarios[i]=EditorGUILayout.ToggleLeft(Scenarios[i],selectedScenarios[i]);
            customOpening=EditorGUILayout.Toggle("Фиксированный диаметр, м",customOpening);
            if(customOpening)opening=EditorGUILayout.FloatField("Диаметр отверстия, м",opening);
            limit=EditorGUILayout.FloatField("Лимит сценария, с",limit);seed=EditorGUILayout.IntField("Seed",seed);
            EditorGUILayout.HelpBox("Ожидание задано названием: большое отверстие — поглощение один раз; малое — без поглощения за лимит. Несовместимые настройки могут дать FAIL, а не автоматический PASS.",MessageType.None);
            if(EditorApplication.isPlaying&&!running)
            {
                var game=WorkshopWorld.Session(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
                if(game!=null)
                {
                    float diameter=EditorGUILayout.FloatField("Ручной диаметр, м",game.VisibleOpeningDiameter);
                    if(GUILayout.Button("Применить размер дыры для ручного теста"))execute(()=>{
                        if(!float.IsFinite(diameter)||diameter<=0)throw new ArgumentException("Нужен конечный положительный диаметр.");
                        game.SetApertureDiameterForValidation(diameter/(game.VisibleOpeningDiameter/game.VisualDiameter));
                    });
                }
            }
        }
        static void RememberPrevious()
        {
            previousResults.Clear();previousResults.AddRange(results.TakeLast(384));
            WorkshopPaths.AtomicText(Path.Combine(WorkshopPaths.EvidenceRoot,"previous-trials.json"),JsonUtility.ToJson(new WorkshopTrialReport{results=previousResults},true));
        }
        static void EnsurePreviousResultsLoaded()
        {
            if(previousResults.Count>0)return;
            string path=Path.Combine(WorkshopPaths.EvidenceRoot,"previous-trials.json");
            if(!File.Exists(path))return;
            try
            {
                var report=JsonUtility.FromJson<WorkshopTrialReport>(File.ReadAllText(path));
                if(report?.results!=null)previousResults.AddRange(report.results.TakeLast(384));
            }
            catch(Exception e){message="Предыдущие результаты не прочитаны: "+e.Message;}
        }
        public static bool TryComparePrevious(WorkshopTrialResult current,out WorkshopTrialResult previous,
            out bool sameInput,out bool sameOutcome)
        {
            previous=null;sameInput=false;sameOutcome=false;
            if(current==null)return false;
            EnsurePreviousResultsLoaded();
            previous=previousResults.LastOrDefault(r=>r.bodyId==current.bodyId&&r.scenario==current.scenario);
            if(previous==null)return false;
            sameInput=SameNormalizedInput(previous,current);
            sameOutcome=SameNormalizedOutcome(previous,current);
            return true;
        }
        static void DrawComparison(WorkshopTrialResult current)
        {
            if(!TryComparePrevious(current,out var previous,out bool sameInput,out bool sameOutcome))return;
            EditorGUILayout.LabelField("Прошлый → текущий",previous.status+" → "+current.status+
                " · input="+(sameInput?"MATCH":"DIFF")+" · outcome="+(sameOutcome?"MATCH":"DIFF"));
            if(sameInput)EditorGUILayout.LabelField("Время / тики",previous.elapsed.ToString("F2")+" с / "+previous.ticks+" → "+current.elapsed.ToString("F2")+" с / "+current.ticks);
        }
        static void BeforeReload()
        {
            if(running)Cancel();
            if(session!=null)session.ScoreCommitted-=Scored;
        }
    }
}
