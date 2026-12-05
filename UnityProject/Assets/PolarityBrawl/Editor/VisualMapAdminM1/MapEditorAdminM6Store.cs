using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public sealed class WorkshopM6UtcClock : IWorkshopM6Clock
    {
        public string UtcNow() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Durable receipts under UserSettings/PolarityBrawlWorkshop/m6a — survives domain
    /// reload and process stop, never under Assets, never in runtime data. One JSON
    /// file per operationId plus one raw source backup per active operation.
    /// </summary>
    public sealed class WorkshopM6FileReceipts : IWorkshopM6Receipts
    {
        readonly string root;
        readonly IWorkshopM6Clock clock;

        public WorkshopM6FileReceipts(IWorkshopM6Clock clock = null, string rootOverride = null)
        {
            this.clock = clock ?? new WorkshopM6UtcClock();
            root = Path.GetFullPath(rootOverride ?? Path.Combine(WorkshopPaths.DraftRoot, "m6a"));
            string assets = Path.GetFullPath(Application.dataPath);
            string prefix = assets.TrimEnd(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (string.Equals(root, assets, StringComparison.Ordinal) ||
                root.StartsWith(prefix, StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidPath,
                    "M6A receipts/backups must live outside Assets.");
        }

        public string Root => root;
        public string ReceiptsDir => Path.Combine(root, "receipts");
        public string BackupsDir => Path.Combine(root, "backups");
        public string ReceiptPath(string operationId) => SafePath(ReceiptsDir, operationId, ".json");
        public string BackupPath(string operationId) => SafePath(BackupsDir, operationId, ".bin");

        static string SafePath(string directory, string operationId, string extension)
        {
            MapEditorAdminM6Validation.RequireOperationId(operationId);
            string fullDirectory = Path.GetFullPath(directory);
            string candidate = Path.GetFullPath(Path.Combine(fullDirectory, operationId + extension));
            string prefix = fullDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                            Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.InvalidPath,
                    "Receipt path escapes its storage root.");
            return candidate;
        }

        public WorkshopM6Receipt Load(string operationId)
        {
            MapEditorAdminM6Validation.RequireOperationId(operationId);
            string path = ReceiptPath(operationId);
            if (!File.Exists(path)) return null;
            try
            {
                var receipt = JsonUtility.FromJson<WorkshopM6Receipt>(File.ReadAllText(path));
                if (receipt == null || receipt.schemaVersion != 1 ||
                    !string.Equals(receipt.operationId, operationId, StringComparison.Ordinal))
                    throw new InvalidDataException("Receipt identity/schema mismatch.");
                receipt.idMap ??= new List<WorkshopM6IdMapping>();
                UpgradeLegacyReceiptKind(receipt);
                return receipt;
            }
            catch (WorkshopM6Exception) { throw; }
            catch (Exception e)
            {
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Unreadable receipt for operation " + operationId + ": " + e.Message);
            }
        }

        static void UpgradeLegacyReceiptKind(WorkshopM6Receipt receipt)
        {
            if (receipt == null ||
                receipt.receiptKind != WorkshopM6ReceiptKind.SaveTransaction ||
                string.IsNullOrEmpty(receipt.requestJson)) return;
            try
            {
                var service = JsonUtility.FromJson<WorkshopM6ServiceRequest>(receipt.requestJson);
                if (service != null && service.command != WorkshopM6ServiceCommand.None &&
                    Enum.IsDefined(typeof(WorkshopM6ServiceCommand), service.command))
                    receipt.receiptKind = WorkshopM6ReceiptKind.ServiceCommand;
            }
            catch
            {
                // The normal save-request parser/receipt-integrity path reports malformed JSON.
            }
        }

        public void Save(WorkshopM6Receipt receipt)
        {
            if (receipt == null) throw new ArgumentNullException(nameof(receipt));
            MapEditorAdminM6Validation.RequireOperationId(receipt.operationId);
            if (receipt.schemaVersion != 1)
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.ReceiptCorrupt,
                    "Unsupported receipt schema " + receipt.schemaVersion + ".");
            Directory.CreateDirectory(ReceiptsDir);
            WorkshopPaths.AtomicText(ReceiptPath(receipt.operationId), JsonUtility.ToJson(receipt));
        }

        public bool Exists(string operationId) =>
            !string.IsNullOrEmpty(operationId) && File.Exists(ReceiptPath(operationId));

        public List<WorkshopM6Receipt> Pending()
        {
            var pending = new List<WorkshopM6Receipt>();
            if (!Directory.Exists(ReceiptsDir)) return pending;
            foreach (var file in Directory.GetFiles(ReceiptsDir, "*.json")
                         .OrderBy(f => f, StringComparer.Ordinal))
            {
                string operationId = Path.GetFileNameWithoutExtension(file);
                try
                {
                    var receipt = Load(operationId);
                    if (receipt != null && !receipt.terminal) pending.Add(receipt);
                }
                catch (WorkshopM6Exception e)
                {
                    pending.Add(new WorkshopM6Receipt
                    {
                        operationId = operationId,
                        phase = WorkshopM6Phase.Failed,
                        terminal = true,
                        status = WorkshopM6Status.Failed,
                        errorCode = e.Code,
                        message = e.Message
                    });
                }
            }
            return pending.OrderBy(r => r.createdUtc ?? "", StringComparer.Ordinal).ToList();
        }

        public void WriteBackup(string operationId, byte[] bytes)
        {
            Directory.CreateDirectory(BackupsDir);
            WorkshopPaths.AtomicBytes(BackupPath(operationId), bytes);
        }

        public byte[] ReadBackup(string operationId)
        {
            string path = BackupPath(operationId);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        public void DeleteBackup(string operationId)
        {
            string path = BackupPath(operationId);
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Lease adapter over the existing single-writer WorkshopWriteLease.</summary>
    public sealed class WorkshopM6WriteLease : IWorkshopM6Lease
    {
        public string ActiveOwner => WorkshopWriteLease.ActiveOwner;
        public string ActiveScenePath => WorkshopWriteLease.ActiveScenePath;

        public bool Claim(string owner, string scenePath, out string reason) =>
            WorkshopWriteLease.Claim(owner, scenePath, out reason);

        public IDisposable AsWriter(string owner) => WorkshopWriteLease.AsWriter(owner);

        public void RequireOwned(string owner, string scenePath)
        {
            string active = WorkshopWriteLease.ActiveOwner;
            string activeScene = WorkshopWriteLease.ActiveScenePath;
            if (!string.Equals(active, owner, StringComparison.Ordinal) ||
                !string.Equals(activeScene, scenePath, StringComparison.Ordinal))
                throw new WorkshopM6Exception(WorkshopM6ErrorCode.WriterLeaseLost,
                    "Writer lease is not bound to this owner and source. Active: " +
                    (active ?? "none") + " @ " + (activeScene ?? "none"),
                    WorkshopM6ScopeVerdict.RejectedLeaseLost);
        }

        public void Release(string owner) => WorkshopWriteLease.Release(owner);
    }

    /// <summary>Source asset bytes: read, hash, atomic rollback write, reimport.</summary>
    public sealed class WorkshopM6AssetStore : IWorkshopM6SourceStore
    {
        public bool Exists(string path) => !string.IsNullOrEmpty(path) && File.Exists(path);
        public byte[] Read(string path) => File.ReadAllBytes(path);
        public void WriteAtomic(string path, byte[] bytes) => WorkshopPaths.AtomicBytes(path, bytes);
        public string HashOf(string path) => WorkshopPaths.FileHash(path);
        public void Reimport(string path) => AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
    }

    /// <summary>
    /// Real scene access. CaptureSaved opens the saved source scene in Single mode —
    /// the same semantics the existing M1–M5 bridges use — and leaves it open as the
    /// transaction's live scene so baseline and apply see identical content.
    /// </summary>
    public sealed class WorkshopM6SceneAccess : IWorkshopM6SceneAccess
    {
        public bool TryGetDirtyLoadedScene(out string scenePath)
        {
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                var scene = SceneManager.GetSceneAt(index);
                if (!scene.IsValid() || !scene.isLoaded || !scene.isDirty) continue;
                scenePath = string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;
                return true;
            }
            scenePath = null;
            return false;
        }

        public WorkshopM6AuthoringSnapshot CaptureSaved(string sourcePath, string sourceHash, out Scene opened)
        {
            opened = EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);
            return MapEditorAdminM6Snapshots.Capture(opened, sourcePath, sourceHash);
        }

        public WorkshopM6AuthoringSnapshot CaptureScene(Scene scene) =>
            MapEditorAdminM6Snapshots.Capture(scene, scene.path, null);

        public GameObject FindIn(Scene scene, string objectKey)
        {
            if (!scene.IsValid() || string.IsNullOrEmpty(objectKey)) return null;
            foreach (var root in scene.GetRootGameObjects())
                if (string.Equals(MapEditorAdminM6Snapshots.IdentityKey(root), objectKey, StringComparison.Ordinal))
                    return root;
            return null;
        }
    }
}
