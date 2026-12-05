using System;
using UnityEditor;
using UnityEngine;
namespace PolarityBrawl.Workshop.Editor
{
    [Serializable] sealed class WorkshopLeaseData { public string owner, scenePath; }
    public static class WorkshopWriteLease
    {
        const string Key="PolarityBrawl.Workshop.WriteLease";
        static string currentWriter;
        static WorkshopLeaseData Read(){var raw=SessionState.GetString(Key,"");return string.IsNullOrEmpty(raw)?null:JsonUtility.FromJson<WorkshopLeaseData>(raw);}
        public static string ActiveOwner=>Read()?.owner;
        public static string ActiveScenePath=>Read()?.scenePath;
        public static bool Claim(string owner,string scenePath,out string reason)
        {
            if(string.IsNullOrEmpty(owner)||string.IsNullOrEmpty(scenePath))throw new ArgumentException("Writer owner and scene are required.");
            if(WorkshopWriteGuard.IsHandoffActive&&!WorkshopWriteGuard.IsBackendWriteAuthorized)
            {reason="Запись заблокирована незавершённой операцией M6B.";return false;}
            var lease=Read();
            if(lease!=null&&lease.owner!=owner){reason="Карта уже редактируется: "+lease.owner;return false;}
            SessionState.SetString(Key,JsonUtility.ToJson(new WorkshopLeaseData{owner=owner,scenePath=scenePath}));reason=null;return true;
        }
        public static void Release(string owner){var lease=Read();if(lease!=null&&lease.owner==owner)SessionState.EraseString(Key);}
        public static IDisposable AsWriter(string owner)
        {
            var lease=Read();if(lease==null||lease.owner!=owner)throw new InvalidOperationException("Нет активного права записи для "+owner+".");
            return new Scope(owner);
        }
        public static void Require()
        {
            if(WorkshopWriteGuard.IsHandoffActive&&!WorkshopWriteGuard.IsBackendWriteAuthorized)
                throw new InvalidOperationException("Запись заблокирована незавершённой операцией M6B; продолжайте через экран M6B.");
            var lease=Read();if(lease!=null&&lease.owner!=currentWriter)
                throw new InvalidOperationException("Запись заблокирована визуальной админкой. Завершите её сеанс или сохраняйте из неё.");
        }
        sealed class Scope:IDisposable{readonly string prior;public Scope(string owner){prior=currentWriter;currentWriter=owner;}public void Dispose(){currentWriter=prior;}}
    }
}
