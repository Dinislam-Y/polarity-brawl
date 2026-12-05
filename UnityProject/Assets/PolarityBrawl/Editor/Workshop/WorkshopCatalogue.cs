using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PolarityBrawl.Runtime;
using PolarityBrawl.Runtime.LivingTraffic;
using PolarityBrawl.Runtime.Workshop;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] public sealed class WorkshopCatalogueEntry
    {
        public string guid,category,label,lastPath,kind,issue;
        public bool favourite,prepared;
    }
    [FilePath("UserSettings/PolarityBrawlWorkshop/catalogue.asset",FilePathAttribute.Location.ProjectFolder)]
    public sealed class WorkshopCatalogue:ScriptableSingleton<WorkshopCatalogue>
    {
        public List<string> categories=new(){"Без категории","Здания","Предметы","Транспорт","Люди","Животные","Дороги","Участки"};
        public List<WorkshopCatalogueEntry> entries=new();
        public static bool IsPreparedPath(string path)=>!string.IsNullOrEmpty(path)&&(path.Contains("/Prefabs/Gameplay/")||path.Contains("/WorkshopContent/"));
        public static string DisplayName(string name)=>(name??"").Replace("PB_GAME_BODY_","").Replace("PB_COL_","").Replace("PB_GAME_","").Replace('_',' ');
        static string SuggestCategory(GameObject prefab,string path)
        {
            if(prefab!=null&&prefab.GetComponent<WorkshopBlock>()!=null)return "Участки";
            if(prefab!=null&&prefab.GetComponent<WorkshopRoadSegment>()!=null)return "Дороги";
            var agent=prefab!=null?prefab.GetComponent<LivingTrafficAgent>():null;
            if(agent!=null)return agent.Role==LivingTrafficRole.Vehicle?"Транспорт":"Люди";
            var text=path.ToLowerInvariant();
            if(text.Contains("/animals/")||text.Contains("animal")||text.Contains("horse"))return "Животные";
            if(text.Contains("human")||text.Contains("person")||text.Contains("male01"))return "Люди";
            if(text.Contains("road")||text.Contains("street"))return "Дороги";
            if(text.Contains("vehicle")||text.Contains("car_")||text.Contains("truck"))return "Транспорт";
            if(text.Contains("house")||text.Contains("building")||text.Contains("hotel")||text.Contains("tower"))return "Здания";
            return "Предметы";
        }
        public void Rescan(bool allAssets=false)
        {
            var existing=entries.ToDictionary(e=>e.guid,StringComparer.Ordinal);
            foreach(var guid in AssetDatabase.FindAssets("t:Prefab",new[]{allAssets?"Assets":"Assets/PolarityBrawl"}))
            {
                string path=AssetDatabase.GUIDToAssetPath(guid);if(path.Contains("/Editor/"))continue;
                if(!existing.TryGetValue(guid,out var entry))
                {entry=new WorkshopCatalogueEntry{guid=guid,label=Path.GetFileNameWithoutExtension(path)};entries.Add(entry);existing.Add(guid,entry);}
                UpdateEntry(entry);
            }
            foreach(var entry in entries)UpdateEntry(entry);
            entries=entries.OrderBy(e=>e.label,StringComparer.CurrentCultureIgnoreCase).ToList();Save(true);
        }
        static void UpdateEntry(WorkshopCatalogueEntry entry)
        {
            string path=AssetDatabase.GUIDToAssetPath(entry.guid);
            if(string.IsNullOrEmpty(path)){entry.issue="MISSING: "+entry.lastPath;return;}
            entry.lastPath=path;var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if(prefab==null){entry.issue="MISSING: "+entry.lastPath;return;}
            entry.kind=SuggestCategory(prefab,path);if(string.IsNullOrEmpty(entry.category))entry.category=entry.kind;
            entry.prepared=prefab.GetComponent<RuntimeCollectibleBody>()!=null||prefab.GetComponent<WorkshopBlock>()!=null||prefab.GetComponent<WorkshopRoadSegment>()!=null;
            entry.issue=prefab.GetComponentsInChildren<Component>(true).Any(c=>c==null)?"Missing Script":
                prefab.GetComponentsInChildren<Renderer>(true).Any(r=>r.sharedMaterials.Any(m=>m==null||m.shader==null||!m.shader.isSupported))?"Проверьте материалы":
                entry.prepared?null:"Оформление: для поглощения нажмите «Подготовить предмет»";
        }
        public void AddCategory(string name)
        {
            name=name?.Trim();if(string.IsNullOrEmpty(name)||categories.Contains(name))return;
            Undo.RecordObject(this,"Новая категория");categories.Add(name);Save(true);
        }
        public void RenameCategory(string oldName,string name)
        {
            name=name?.Trim();if(string.IsNullOrEmpty(name)||categories.Contains(name))throw new ArgumentException("Категория уже есть или имя пустое.");
            int index=categories.IndexOf(oldName);if(index<0)throw new ArgumentException("Категория не найдена.");
            Undo.RecordObject(this,"Переименовать категорию");categories[index]=name;
            foreach(var entry in entries)if(entry.category==oldName)entry.category=name;Save(true);
        }
        public void SetCategory(string guid,string category)
        {
            if(!categories.Contains(category))throw new ArgumentException("Категория не найдена.");
            var entry=entries.FirstOrDefault(e=>e.guid==guid);if(entry==null)return;
            Undo.RecordObject(this,"Категория предмета");entry.category=category;Save(true);
        }
        public void ToggleFavourite(WorkshopCatalogueEntry entry){Undo.RecordObject(this,"Избранное");entry.favourite=!entry.favourite;Save(true);}
        public IEnumerable<WorkshopCatalogueEntry> Search(string query,string category,bool favourites)=>entries.Where(e=>
            (string.IsNullOrEmpty(category)||e.category==category)&&(!favourites||e.favourite)&&
            (string.IsNullOrEmpty(query)||DisplayName(e.label).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0||(e.kind??"").IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0));
        public void Persist()=>Save(true);
    }
}
