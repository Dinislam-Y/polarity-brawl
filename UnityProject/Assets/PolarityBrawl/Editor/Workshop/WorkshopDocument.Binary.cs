using System;
using System.IO;
using System.Text;
namespace PolarityBrawl.Workshop.Editor
{
    public static partial class WorkshopDocument
    {
        public static byte[] SceneBytes(WorkshopDraft draft)
        {
            if (draft == null || string.IsNullOrEmpty(draft.sceneText)) throw new InvalidDataException("Нет данных сцены.");
            if (string.IsNullOrEmpty(draft.sceneEncoding)) return Encoding.UTF8.GetBytes(draft.sceneText); // Legacy text-only drafts.
            if (draft.sceneEncoding != "base64") throw new InvalidDataException("Неизвестная кодировка сцены.");
            try { return Convert.FromBase64String(draft.sceneText); }
            catch (FormatException e) { throw new InvalidDataException("Повреждены бинарные данные сцены.", e); }
        }
    }
}
