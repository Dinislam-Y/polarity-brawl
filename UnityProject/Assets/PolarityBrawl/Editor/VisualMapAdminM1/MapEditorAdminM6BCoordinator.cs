using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PolarityBrawl.Workshop.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    public enum MapEditorAdminM6BPhase
    {
        None,
        ConfirmingService,
        PreflightAfterStage,
        ReviewReady,
        ReviewRejected,
        PreflightAfterApply,
        ServiceDispatch,
        ResumeVerify,
        ReceiptLocked,
        ResultReady
    }

    [Serializable]
    public sealed class MapEditorAdminM6BOperation
    {
        public string operationId;
        public string sourcePath;
        public string sourceHash;
        public string origin;
        public string projectionFingerprint;
        public string reviewFingerprint;
        public string writerOwner;
        public string message;
        public string commandFingerprint;
        public MapEditorAdminM6BPhase phase;
        public bool handoffActive;
        public WorkshopM6Request request;
        public WorkshopM6ServiceRequest serviceRequest;
        public WorkshopM6ServiceCommand confirmingCommand;
        public WorkshopM6Diff diff;
        public List<WorkshopM6Issue> issues = new();
        public WorkshopM6Result result;
    }

    /// <summary>
    /// Bridges the existing M1–M5 runtime Canvas to the M6A transaction facade.
    /// It only stages typed requests in SessionState while Play is running. All
    /// validation, diffing and writes happen in Edit Mode through the existing
    /// M6A ports and transaction; this class never writes authoring sources.
    /// </summary>
    [InitializeOnLoad]
    public static class MapEditorAdminM6BCoordinator
    {
        const string StateKey = "PolarityBrawl.VisualAdminM6B.Operation.v1";
        const string InventorySchema = "M6B-projection-v1";
        static readonly object ResumeOwnerToken = new();
        static bool initialized;
        static bool processing;

        static MapEditorAdminM6BCoordinator()
        {
            EnsureInitialized();
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        /// <summary>
        /// The durable write-boundary marker lives in the neutral Workshop
        /// guard so the lower-level bridges can query it without referencing
        /// this assembly. It survives domain reload and fails closed.
        /// </summary>
        public static bool IsHandoffActive => WorkshopWriteGuard.IsHandoffActive;
        public static bool IsM6ABackendWriteAuthorized => WorkshopWriteGuard.IsBackendWriteAuthorized;
        public static MapEditorAdminM6BOperation Current => Load();

        public static bool EnsureInitialized()
        {
            if (initialized) return true;
            initialized = MapEditorAdminM6ResumeGuard.Register(ResumeOwnerToken, ApproveServiceReplay);
            if (!initialized) Debug.LogError("M6B could not register its exclusive M6A service-resume guard.");
            return initialized;
        }

        public static string SourcePathForUi() => ResolveSourcePath();
        public static string SourceHashForUi() => SafeFileHash(ResolveSourcePath());

        public static void AcknowledgeCompletedResult()
        {
            var operation = Load();
            if (operation == null || operation.phase != MapEditorAdminM6BPhase.ResultReady ||
                operation.handoffActive)
            {
                MapEditorAdminM6BUi.SetStatus("Итог ещё не подтверждён; операция остаётся на экране.");
                return;
            }
            // Acknowledgement from restored state requires the same exact
            // success proof; an absent/mismatched/unknown stored result
            // re-locks the operation and re-engages the durable marker.
            if (!IsProvenCompletedResult(operation, operation.result, out string reason))
            {
                operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
                operation.handoffActive = true;
                operation.message = "Сохранённый итог не прошёл проверку успеха: " + reason +
                    ". Замок восстановлен — доступна проверка квитанции.";
                Save(operation);
                MapEditorAdminM6BUi.Refresh();
                return;
            }
            ClearOperation(operation);
            MapEditorAdminM6BUi.ClosePanel();
        }

        static MapEditorAdminM6BOperation Load()
        {
            string raw = SessionState.GetString(StateKey, "");
            if (string.IsNullOrEmpty(raw)) return null;
            try { return JsonUtility.FromJson<MapEditorAdminM6BOperation>(raw); }
            catch { return null; }
        }

        static void Save(MapEditorAdminM6BOperation operation)
        {
            SessionState.SetString(StateKey, JsonUtility.ToJson(operation));
            // Every marker transition goes through the neutral guard: the
            // Workshop bridges observe exactly the durable handoff state.
            if (operation != null && operation.handoffActive)
                WorkshopWriteGuard.EngageHandoff(operation.operationId);
            else
                WorkshopWriteGuard.ReleaseHandoff(operation?.operationId);
        }

        static void ClearOperation(MapEditorAdminM6BOperation operation)
        {
            WorkshopWriteGuard.ReleaseHandoff(operation?.operationId);
            SessionState.EraseString(StateKey);
        }

        public static bool RequestSaveFromPlay(string origin)
        {
            if (!EnsureInitialized())
            {
                MapEditorAdminM6BUi.SetStatus("M6A recovery guard не зарегистрирован; запрос не отправлен.");
                return false;
            }
            if (!EditorApplication.isPlaying)
            {
                MapEditorAdminM6BUi.SetStatus("M6B Save доступен из Play Mode Visual Admin.");
                return false;
            }
            if (IsHandoffActive)
            {
                MapEditorAdminM6BUi.SetStatus("M6B уже проверяет или применяет эту операцию.");
                return false;
            }
            if (HasOpenLegacyWorkshop())
            {
                MapEditorAdminM6BUi.SetStatus("Закройте отдельное окно World Workshop. M6B не может защитить его записи.");
                return false;
            }

            WorkshopAnimation.StopPreview();
            if (!TryComposeRequest(origin, out var request, out var sourcePath,
                    out var sourceHash, out var reason))
            {
                MapEditorAdminM6BUi.SetStatus(reason);
                return false;
            }
            var inventory = MapEditorAdminM6ResumeGuard.ScanReceiptInventory(null);
            if (!inventory.allowed)
            {
                MapEditorAdminM6BUi.SetStatus("M6A receipts заблокированы: " + inventory.reason);
                return false;
            }

            var operation = new MapEditorAdminM6BOperation
            {
                operationId = request.operationId,
                sourcePath = sourcePath,
                sourceHash = sourceHash,
                origin = origin ?? "visual-admin",
                request = request,
                phase = MapEditorAdminM6BPhase.PreflightAfterStage,
                handoffActive = true,
                writerOwner = WorkshopWriteLease.ActiveOwner,
                projectionFingerprint = ProjectionFingerprint(),
                message = "Подготовка проверки M6A. Исходник пока не меняется."
            };
            Save(operation);
            MapEditorAdminM6BUi.SetStatus(operation.message);
            EditorApplication.ExitPlaymode();
            return true;
        }

        public static void ApplyReviewedRequest()
        {
            var operation = Load();
            if (!EditorApplication.isPlaying || operation == null ||
                operation.phase != MapEditorAdminM6BPhase.ReviewReady ||
                operation.request == null)
            {
                MapEditorAdminM6BUi.SetStatus("Нет готовой к применению проверки M6B.");
                return;
            }
            if (!string.Equals(operation.projectionFingerprint, ProjectionFingerprint(),
                    StringComparison.Ordinal))
            {
                operation.phase = MapEditorAdminM6BPhase.ReviewRejected;
                operation.message = "Состояние редактора изменилось после просмотра. Отмените и создайте новую проверку.";
                operation.diff = null;
                operation.issues = new List<WorkshopM6Issue>();
                Save(operation);
                MapEditorAdminM6BUi.Refresh();
                return;
            }
            operation.phase = MapEditorAdminM6BPhase.PreflightAfterApply;
            operation.message = "Повторно сверяю источник, черновики и writer перед единственной записью.";
            Save(operation);
            EditorApplication.ExitPlaymode();
        }

        public static void CancelReview()
        {
            var operation = Load();
            if (operation == null || !EditorApplication.isPlaying ||
                operation.phase == MapEditorAdminM6BPhase.ReceiptLocked ||
                operation.phase == MapEditorAdminM6BPhase.ServiceDispatch ||
                operation.phase == MapEditorAdminM6BPhase.ResumeVerify ||
                operation.phase == MapEditorAdminM6BPhase.PreflightAfterApply)
            {
                MapEditorAdminM6BUi.SetStatus("Эту операцию уже нельзя безопасно отменить.");
                return;
            }
            // Fail closed: the marker clears only for a confirmed pre-submit
            // operation — no durable receipt and no matching pending entry.
            if (!ConfirmedNoDurableReceipt(operation, out string blockReason))
            {
                operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
                operation.handoffActive = true;
                operation.message = blockReason;
                Save(operation);
                MapEditorAdminM6BUi.Refresh();
                return;
            }
            MapEditorAdminM6ResumeGuard.Unregister(ResumeOwnerToken);
            initialized = false;
            ClearOperation(operation);
            EnsureInitialized();
            MapEditorAdminM6BUi.ClosePanel();
        }

        /// <summary>
        /// True only when the durable store provably has no receipt for this
        /// operation: StatusOf==null AND no matching pending entry. Any StatusOf
        /// failure, pending receipt, terminal-but-unreconciled receipt, or
        /// ambiguous identity returns false so the caller keeps ReceiptLocked.
        /// An empty/missing operationId can never prove absence — it fails
        /// closed as well.
        /// </summary>
        static bool ConfirmedNoDurableReceipt(MapEditorAdminM6BOperation operation, out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(operation?.operationId))
            {
                reason = "У операции нет operationId — отсутствие durable-квитанции " +
                         "недоказуемо. Отмена запрещена — замок сохранён.";
                return false;
            }
            WorkshopM6Result stored;
            try { stored = MapEditorAdminM6.StatusOf(operation.operationId); }
            catch (Exception e)
            {
                reason = "Проверка квитанции M6A не удалась (" + e.Message +
                         "). Отмена запрещена — замок сохранён.";
                return false;
            }
            if (stored != null)
            {
                reason = stored.operationId == operation.operationId
                    ? "Для операции есть durable-квитанция M6A (" + stored.status +
                      (stored.reconciled ? ", сверена" : ", не сверена") +
                      "). Отмена запрещена — замок сохранён."
                    : "Квитанция M6A вернулась с чужим operationId. Отмена запрещена — замок сохранён.";
                return false;
            }
            List<WorkshopM6Receipt> pending;
            try { pending = MapEditorAdminM6.Pending(); }
            catch (Exception e)
            {
                reason = "Инвентарь квитанций M6A недоступен (" + e.Message +
                         "). Отмена запрещена — замок сохранён.";
                return false;
            }
            if (pending != null &&
                pending.Any(r => r != null && r.operationId == operation.operationId))
            {
                reason = "В хранилище M6A есть незавершённая квитанция этой операции. " +
                         "Отмена запрещена — замок сохранён.";
                return false;
            }
            return true;
        }

        public static void BeginServiceConfirmation(WorkshopM6ServiceCommand command)
        {
            if (!EditorApplication.isPlaying)
            {
                MapEditorAdminM6BUi.SetStatus("Команды M6B запускаются из Play Mode Visual Admin.");
                return;
            }
            if (command == WorkshopM6ServiceCommand.None) return;
            if (IsHandoffActive)
            {
                MapEditorAdminM6BUi.SetStatus("Сначала завершите или подтвердите текущую операцию M6B.");
                return;
            }
            var operation = new MapEditorAdminM6BOperation
            {
                operationId = Guid.NewGuid().ToString("N"),
                confirmingCommand = command,
                phase = MapEditorAdminM6BPhase.ConfirmingService,
                handoffActive = false
            };
            if (command is WorkshopM6ServiceCommand.ReloadSource or
                WorkshopM6ServiceCommand.DiscardDraft)
            {
                // The destructive confirmation shows the concrete effects plus
                // the full §3.9 inventory, bound to the fingerprint captured
                // only after the preview restored the pose.
                WorkshopAnimation.StopPreview();
                operation.projectionFingerprint = ProjectionFingerprint();
                operation.message = ServiceConfirmationText(command,
                    operation.projectionFingerprint, false);
            }
            else operation.message = ServiceEffects(command);
            Save(operation);
            MapEditorAdminM6BUi.Refresh();
        }

        public static void CancelServiceConfirmation()
        {
            var operation = Load();
            if (operation?.phase != MapEditorAdminM6BPhase.ConfirmingService) return;
            ClearOperation(operation);
            MapEditorAdminM6BUi.Refresh();
        }

        public static void ConfirmServiceCommand()
        {
            var operation = Load();
            if (!EditorApplication.isPlaying || operation == null ||
                operation.phase != MapEditorAdminM6BPhase.ConfirmingService)
            {
                MapEditorAdminM6BUi.SetStatus("Нет команды, ожидающей подтверждения.");
                return;
            }
            if (operation.confirmingCommand == WorkshopM6ServiceCommand.ResetTest)
            {
                DispatchPlaySafeReset(operation);
                return;
            }
            if (HasOpenLegacyWorkshop())
            {
                MapEditorAdminM6BUi.SetStatus("Закройте отдельное окно World Workshop перед командой.");
                return;
            }
            bool destructive = operation.confirmingCommand is
                WorkshopM6ServiceCommand.ReloadSource or WorkshopM6ServiceCommand.DiscardDraft;
            // Inventory/fingerprint capture only after the preview restored the pose.
            WorkshopAnimation.StopPreview();
            if (destructive)
            {
                string observed = ProjectionFingerprint();
                if (!string.Equals(operation.projectionFingerprint, observed,
                        StringComparison.Ordinal))
                {
                    // The displayed effects bind to the shown inventory: any
                    // drift refuses dispatch and forces a fresh review.
                    operation.projectionFingerprint = observed;
                    operation.message = ServiceConfirmationText(
                        operation.confirmingCommand, observed, true);
                    Save(operation);
                    MapEditorAdminM6BUi.Refresh();
                    return;
                }
                string blocked = BlockingServiceMarker();
                if (blocked != null)
                {
                    operation.message = blocked + "\n" + ServiceConfirmationText(
                        operation.confirmingCommand, observed, false);
                    Save(operation);
                    MapEditorAdminM6BUi.Refresh();
                    return;
                }
            }
            // The complete receipt inventory re-runs before every first dispatch.
            var inventory = MapEditorAdminM6ResumeGuard.ScanReceiptInventory(null);
            if (!inventory.allowed)
            {
                operation.message = "Команда остановлена: " + inventory.reason;
                operation.phase = MapEditorAdminM6BPhase.ReviewRejected;
                Save(operation);
                MapEditorAdminM6BUi.Refresh();
                return;
            }

            string sourcePath = ResolveSourcePath();
            string sourceHash = SafeFileHash(sourcePath);
            operation.sourcePath = sourcePath;
            operation.sourceHash = sourceHash;
            operation.serviceRequest = new WorkshopM6ServiceRequest
            {
                operationId = operation.operationId,
                command = operation.confirmingCommand,
                scenePath = sourcePath,
                confirmRecoveryPurge = operation.confirmingCommand == WorkshopM6ServiceCommand.DiscardDraft,
                recoveredName = operation.confirmingCommand == WorkshopM6ServiceCommand.Recover
                    ? "Recovered_M6B_" + operation.operationId.Substring(0, 8)
                    : ""
            };
            operation.commandFingerprint = MapEditorAdminM6Recovery.ServiceFingerprint(operation.serviceRequest);
            operation.projectionFingerprint = ProjectionFingerprint();
            operation.writerOwner = WorkshopWriteLease.ActiveOwner;
            operation.phase = MapEditorAdminM6BPhase.ServiceDispatch;
            operation.handoffActive = true;
            operation.message = "Команда подтверждена. Проверяю данные ещё раз в Edit Mode.";
            Save(operation);
            EditorApplication.ExitPlaymode();
        }

        static void DispatchPlaySafeReset(MapEditorAdminM6BOperation operation)
        {
            var inventory = MapEditorAdminM6ResumeGuard.ScanReceiptInventory(null);
            if (!inventory.allowed)
            {
                MapEditorAdminM6BUi.SetStatus("Reset Test остановлен: " + inventory.reason);
                return;
            }
            operation.serviceRequest = new WorkshopM6ServiceRequest
            {
                operationId = operation.operationId,
                command = WorkshopM6ServiceCommand.ResetTest
            };
            operation.commandFingerprint =
                MapEditorAdminM6Recovery.ServiceFingerprint(operation.serviceRequest);
            operation.result = RunAuthorizedM6A(() => MapEditorAdminM6.Dispatch(operation.serviceRequest));
            // Same centralized proof as every other path: only the exact
            // durable Completed+reconciled receipt unlocks; anything else
            // keeps ReceiptLocked and the durable handoff marker.
            TryCompleteResult(operation);
            Save(operation);
            MapEditorAdminM6BUi.Refresh();
        }

        public static void RefreshResult()
        {
            var operation = Load();
            if (operation == null || string.IsNullOrEmpty(operation.operationId)) return;
            operation.result = MapEditorAdminM6.StatusOf(operation.operationId);
            if (operation.result == null)
            {
                operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
                operation.handoffActive = true;
                operation.message = "Durable-квитанция операции не найдена. Замок сохранён.";
            }
            else TryCompleteResult(operation);
            Save(operation);
            MapEditorAdminM6BUi.Refresh();
        }

        /// <summary>
        /// Ask M6A to resume the exact persisted receipt for the locked
        /// operation — never a re-submit and never a new operationId. The
        /// durable receipt is verified in Edit Mode before the single
        /// Resume(operationId) call; the M6B resume guard stays registered.
        /// </summary>
        public static void RequestLockedResume()
        {
            var operation = Load();
            if (!EditorApplication.isPlaying || operation == null ||
                operation.phase != MapEditorAdminM6BPhase.ReceiptLocked ||
                string.IsNullOrEmpty(operation.operationId))
            {
                MapEditorAdminM6BUi.SetStatus("Повтор доступен только для заблокированной операции M6B.");
                return;
            }
            // A fresh exact StatusOf must prove the same nonterminal resumable
            // receipt — terminal, mismatched or unknown state stays locked.
            if (!TryReadResumableReceipt(operation, out _, out string reason))
            {
                operation.handoffActive = true;
                operation.message = "M6A Resume не разрешён: " + reason +
                    ". Замок сохранён; доступна проверка квитанции.";
                Save(operation);
                MapEditorAdminM6BUi.Refresh();
                return;
            }
            operation.phase = MapEditorAdminM6BPhase.ResumeVerify;
            operation.handoffActive = true;
            operation.message = "Проверяю durable-квитанцию и повторяю ту же операцию через M6A Resume. Новый ID не создаётся.";
            Save(operation);
            EditorApplication.ExitPlaymode();
        }

        public static void OpenPanel()
        {
            if (!EditorApplication.isPlaying)
            {
                MapEditorAdminM6BUi.SetStatus("Откройте Visual Map Admin в Play Mode.");
                return;
            }
            MapEditorAdminM6BUi.ShowPanel();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            var operation = Load();
            if (operation == null || !operation.handoffActive) return;
            if (change == PlayModeStateChange.EnteredEditMode)
                EditorApplication.delayCall += ProcessInEditMode;
            else if (change == PlayModeStateChange.EnteredPlayMode)
                EditorApplication.delayCall += MapEditorAdminM6BUi.ShowPanel;
        }

        static void ProcessInEditMode()
        {
            if (processing || EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            processing = true;
            try
            {
                var operation = Load();
                if (operation == null || !operation.handoffActive) return;
                if (operation.phase == MapEditorAdminM6BPhase.PreflightAfterStage ||
                    operation.phase == MapEditorAdminM6BPhase.PreflightAfterApply)
                    ProcessSave(operation);
                else if (operation.phase == MapEditorAdminM6BPhase.ServiceDispatch)
                    ProcessService(operation);
                else if (operation.phase == MapEditorAdminM6BPhase.ResumeVerify)
                    ProcessResume(operation);
            }
            catch (Exception e)
            {
                var operation = Load();
                if (operation != null)
                {
                    // Unknown outcome → keep the lock. A pre-submit failure with
                    // provably no durable receipt may still be cancelled.
                    operation.phase = operation.request != null &&
                        ConfirmedNoDurableReceipt(operation, out _)
                        ? MapEditorAdminM6BPhase.ReviewRejected
                        : MapEditorAdminM6BPhase.ReceiptLocked;
                    operation.message = "M6B остановил операцию без подтверждённого исхода: " + e.Message;
                    if (operation.phase == MapEditorAdminM6BPhase.ReceiptLocked)
                        operation.handoffActive = true;
                    Save(operation);
                    ReturnToVisualAdminPlayMode();
                }
            }
            finally { processing = false; }
        }

        static void ProcessSave(MapEditorAdminM6BOperation operation)
        {
            if (!string.Equals(operation.projectionFingerprint, ProjectionFingerprint(),
                    StringComparison.Ordinal))
            {
                RejectBeforeWrite(operation,
                    "Пока шла проверка, состояние редактора изменилось. Source не записан.");
                return;
            }
            if (!string.Equals(operation.sourceHash, SafeFileHash(operation.sourcePath),
                    StringComparison.Ordinal))
            {
                RejectBeforeWrite(operation,
                    "Файл-источник изменился. Source не записан; начните проверку заново.");
                return;
            }
            if (HasOpenLegacyWorkshop())
            {
                RejectBeforeWrite(operation,
                    "Открыто отдельное окно World Workshop. Source не записан.");
                return;
            }
            var inventory = MapEditorAdminM6ResumeGuard.ScanReceiptInventory(null);
            if (!inventory.allowed)
            {
                RejectBeforeWrite(operation,
                    "В хранилище M6A есть незавершённая или неизвестная операция: " + inventory.reason);
                return;
            }

            WorkshopM6Diff diff = null;
            List<WorkshopM6Issue> issues = new();
            WorkshopM6AuthoringSnapshot baseline = null;
            var ports = MapEditorAdminM6.BuildPorts();
            try
            {
                string reason;
                var availability = MapEditorAdminM6.ScopeAvailability(operation.request, out reason);
                if (availability != WorkshopM6ScopeVerdict.Allowed)
                    issues.Add(MapEditorAdminM6Validation.Issue(WorkshopM6ErrorCode.ScopeRejected,
                        "scope", string.IsNullOrEmpty(reason) ? availability.ToString() : reason,
                        availability));
                issues.AddRange(MapEditorAdminM6Validation.ValidateRequest(operation.request, ports));
                if (issues.Count == 0)
                {
                    baseline = ports.Scenes.CaptureSaved(operation.sourcePath,
                        operation.sourceHash, out Scene opened);
                    issues.AddRange(MapEditorAdminM6Validation.ValidateSceneScope(operation.request, opened));
                    if (issues.Count == 0)
                        diff = MapEditorAdminM6Diff.Declare(operation.request, baseline);
                }
            }
            catch (WorkshopM6Exception e)
            {
                issues.Add(MapEditorAdminM6Validation.Issue(e.Code, "preflight", e.Message, e.Verdict));
            }
            catch (Exception e)
            {
                issues.Add(MapEditorAdminM6Validation.Issue(WorkshopM6ErrorCode.InternalError,
                    "preflight", "M6A read-only preflight failed: " + e.Message));
            }
            finally { RestoreVisualAdminScene(); }

            if (issues.Count > 0 || diff == null)
            {
                operation.issues = issues;
                operation.diff = diff;
                operation.phase = MapEditorAdminM6BPhase.ReviewRejected;
                operation.message = issues.FirstOrDefault()?.message ?? "M6A не вернул проверяемый diff.";
                Save(operation);
                ReturnToVisualAdminPlayMode();
                return;
            }

            if (operation.phase == MapEditorAdminM6BPhase.PreflightAfterStage)
            {
                operation.diff = diff;
                operation.issues = new List<WorkshopM6Issue>();
                operation.reviewFingerprint = diff.fingerprint;
                operation.phase = MapEditorAdminM6BPhase.ReviewReady;
                operation.message = "Проверка готова. Source не менялся; просмотрите diff и нажмите Apply.";
                Save(operation);
                ReturnToVisualAdminPlayMode();
                return;
            }

            if (operation.phase != MapEditorAdminM6BPhase.PreflightAfterApply ||
                !string.Equals(operation.reviewFingerprint, diff.fingerprint, StringComparison.Ordinal))
            {
                RejectBeforeWrite(operation,
                    "Повторный diff отличается от просмотренного. Source не записан.");
                return;
            }

            // Re-read all projection and file inputs immediately before the only writer call.
            if (!string.Equals(operation.projectionFingerprint, ProjectionFingerprint(), StringComparison.Ordinal) ||
                !string.Equals(operation.sourceHash, SafeFileHash(operation.sourcePath), StringComparison.Ordinal))
            {
                RejectBeforeWrite(operation,
                    "Повторная проверка обнаружила новое состояние. Source не записан.");
                return;
            }
            operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
            operation.message = "M6A выполняет единственную запись.";
            Save(operation);
            operation.result = RunAuthorizedM6A(() => MapEditorAdminM6.Submit(operation.request));
            TryCompleteResult(operation);
            Save(operation);
            ReturnToVisualAdminPlayMode();
        }

        static void ProcessService(MapEditorAdminM6BOperation operation)
        {
            if (operation.serviceRequest == null)
                throw new InvalidOperationException("Подтверждённая команда отсутствует.");
            if (!string.Equals(operation.projectionFingerprint, ProjectionFingerprint(),
                    StringComparison.Ordinal))
            {
                RejectBeforeWrite(operation,
                    "Состояние редактора изменилось после подтверждения команды. Команда не запущена.");
                return;
            }
            var inventory = MapEditorAdminM6ResumeGuard.ScanReceiptInventory(
                operation.serviceRequest);
            if (!inventory.allowed)
            {
                RejectBeforeWrite(operation,
                    "Команда остановлена: хранилище M6A не прошло полную проверку. " + inventory.reason);
                return;
            }
            if (operation.serviceRequest.command is WorkshopM6ServiceCommand.ReloadSource or
                    WorkshopM6ServiceCommand.DiscardDraft)
            {
                // Re-prove draft readability at the dispatch boundary itself:
                // the fingerprint binds its identity, and an unreadable or
                // ambiguous draft keeps the destructive command blocked
                // fail-closed here even if it matched the stored approval.
                if (!DraftContentReadable())
                {
                    RejectBeforeWrite(operation,
                        "Recovery draft существует, но его содержимое не читается. " +
                        "Команда не запущена; файл сохранён.");
                    return;
                }
                if (!MapEditorAdminM6ResumeGuard.Register(ResumeOwnerToken, ApproveServiceReplay))
                    throw new InvalidOperationException("M6B не удерживает эксклюзивное разрешение на повтор опасной команды.");
            }

            operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
            operation.message = "Запускаю подтверждённую команду через M6A.";
            Save(operation);
            operation.result = RunAuthorizedM6A(() => MapEditorAdminM6.Dispatch(operation.serviceRequest));
            TryCompleteResult(operation);
            Save(operation);
            ReturnToVisualAdminPlayMode();
        }

        /// <summary>
        /// Edit-Mode resume step: verify the durable receipt for the exact
        /// stored operationId, then call the existing M6A Resume(operationId)
        /// once — never a re-submit and never a new operationId. Save receipts
        /// route through the save-transaction resume and service receipts
        /// through the guarded recovery replay; the facade picks by
        /// receiptKind. The write lock stays engaged the whole time.
        /// </summary>
        static void ProcessResume(MapEditorAdminM6BOperation operation)
        {
            var stored = MapEditorAdminM6.StatusOf(operation.operationId);
            // Nonterminal in an M6A-resumable status: save receipts resume from
            // Pending/Running; service receipts only ever persist Pending.
            bool resumable = operation.request != null
                ? stored?.status is WorkshopM6Status.Pending or WorkshopM6Status.Running
                : stored?.status == WorkshopM6Status.Pending;
            if (stored == null || stored.operationId != operation.operationId ||
                !MatchesStoredRequest(operation, stored) || !resumable)
            {
                operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
                operation.handoffActive = true;
                operation.message = "Durable-квитанция операции не найдена, не совпадает с исходным " +
                                    "запросом или уже терминальна. Замок сохранён — повторная " +
                                    "отправка не выполнялась.";
                Save(operation);
                ReturnToVisualAdminPlayMode();
                return;
            }
            var resumed = RunAuthorizedM6A(() => MapEditorAdminM6.Resume(operation.operationId));
            if (resumed == null)
                throw new InvalidOperationException("M6A Resume вернул пустой итог.");
            operation.result = resumed;
            if (TryCompleteResult(operation))
                operation.message = "Операция доведена до завершения через M6A Resume. " +
                                    (resumed.message ?? "");
            Save(operation);
            ReturnToVisualAdminPlayMode();
        }

        /// <summary>
        /// The durable receipt must prove it belongs to the exact stored
        /// request — save receipts by the transaction request fingerprint,
        /// service receipts by the confirmed service fingerprint — before a
        /// single Resume call is allowed.
        /// </summary>
        static bool MatchesStoredRequest(MapEditorAdminM6BOperation operation, WorkshopM6Result stored)
        {
            if (operation.request != null)
                return stored.receiptKind == WorkshopM6ReceiptKind.SaveTransaction &&
                       string.Equals(stored.requestFingerprint,
                           MapEditorAdminM6Transaction.RequestFingerprint(operation.request),
                           StringComparison.Ordinal);
            if (operation.serviceRequest != null)
            {
                // The exact stored request fingerprint: the confirmed value
                // when persisted, recomputed from the stored request otherwise
                // (a restored operation saved before the fingerprint field
                // existed still proves the same deterministic fingerprint).
                string expected = string.IsNullOrEmpty(operation.commandFingerprint)
                    ? MapEditorAdminM6Recovery.ServiceFingerprint(operation.serviceRequest)
                    : operation.commandFingerprint;
                return stored.receiptKind == WorkshopM6ReceiptKind.ServiceCommand &&
                       string.Equals(stored.requestFingerprint, expected,
                           StringComparison.Ordinal);
            }
            return false;
        }

        /// <summary>
        /// The single exact success proof required before entering
        /// ResultReady, unlocking the handoff, or acknowledging a result: the
        /// result must belong to this operationId, carry the correct
        /// receiptKind and the exact stored request fingerprint, report status
        /// Completed and reconciled=true. Any absent, mismatched or unknown
        /// value returns false so the caller keeps ReceiptLocked and the
        /// durable handoff marker.
        /// </summary>
        static bool IsProvenCompletedResult(MapEditorAdminM6BOperation operation,
            WorkshopM6Result result, out string reason)
        {
            reason = null;
            if (operation == null || string.IsNullOrEmpty(operation.operationId))
            {
                reason = "нет сохранённого operationId";
                return false;
            }
            if (result == null)
            {
                reason = "результат отсутствует";
                return false;
            }
            if (!string.Equals(result.operationId, operation.operationId,
                    StringComparison.Ordinal))
            {
                reason = "результат относится к другой операции";
                return false;
            }
            if (!MatchesStoredRequest(operation, result))
            {
                reason = "тип квитанции или отпечаток запроса не совпадает " +
                         "с сохранённым запросом";
                return false;
            }
            if (result.status != WorkshopM6Status.Completed)
            {
                reason = "статус " + result.status + " — не Completed";
                return false;
            }
            if (!result.reconciled)
            {
                reason = "квитанция не сверена (reconciled=false)";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Fresh durable proof that the stored receipt for this operation is
        /// still nonterminal and resumable by M6A: same operationId, matching
        /// receipt kind/request fingerprint, and status Pending/Running.
        /// Terminal, mismatched, unknown or unreadable state returns false —
        /// never a blind Resume and never a replacement submit.
        /// </summary>
        public static bool HasResumableStoredReceipt(MapEditorAdminM6BOperation operation) =>
            TryReadResumableReceipt(operation, out _, out _);

        static bool TryReadResumableReceipt(MapEditorAdminM6BOperation operation,
            out WorkshopM6Result stored, out string reason)
        {
            stored = null;
            reason = null;
            if (operation == null || string.IsNullOrEmpty(operation.operationId))
            {
                reason = "нет сохранённого operationId";
                return false;
            }
            WorkshopM6Result result;
            try { result = MapEditorAdminM6.StatusOf(operation.operationId); }
            catch (Exception e)
            {
                reason = "StatusOf не удался: " + e.Message;
                return false;
            }
            if (result == null)
            {
                reason = "durable-квитанция отсутствует";
                return false;
            }
            if (!string.Equals(result.operationId, operation.operationId,
                    StringComparison.Ordinal) ||
                !MatchesStoredRequest(operation, result))
            {
                reason = "квитанция не совпадает с сохранённым запросом";
                return false;
            }
            // Nonterminal in an M6A-resumable status: save receipts resume from
            // Pending/Running; service receipts only ever persist Pending.
            bool resumable = operation.request != null
                ? result.status is WorkshopM6Status.Pending or WorkshopM6Status.Running
                : result.status == WorkshopM6Status.Pending;
            if (!resumable)
            {
                reason = "квитанция терминальна или неизвестна: " + result.status;
                return false;
            }
            stored = result;
            return true;
        }

        /// <summary>
        /// Success gate: only an exact durable Completed + reconciled receipt
        /// for this operationId/request fingerprint unlocks the handoff, and
        /// only after the allowed projection transitions were applied. If
        /// surgical cleanup cannot be proven safe the lock stays engaged and
        /// the gap is reported instead.
        /// </summary>
        static bool TryCompleteResult(MapEditorAdminM6BOperation operation)
        {
            if (!IsProvenCompletedResult(operation, operation.result, out string proofReason))
            {
                operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
                operation.handoffActive = true;
                operation.message = "Итог M6A не доказан (" + proofReason + "). " +
                    "Данные остаются заблокированы. " + (operation.result?.message ?? "");
                Save(operation);
                MapEditorAdminM6BUi.Refresh();
                return false;
            }
            if (!TryApplyProjectionTransitions(operation, out string reason))
            {
                operation.phase = MapEditorAdminM6BPhase.ReceiptLocked;
                operation.handoffActive = true;
                operation.message = "Квитанция завершена и сверена, но проекции не свелись безопасно: " +
                                    reason + " Замок сохранён.";
                Save(operation);
                MapEditorAdminM6BUi.Refresh();
                return false;
            }
            operation.phase = MapEditorAdminM6BPhase.ResultReady;
            operation.handoffActive = false;
            operation.message = operation.result?.message;
            return true;
        }

        /// <summary>
        /// M6A reconciliation owns pending/draft clearing, id remaps, source
        /// hashes and catalogue effects — M6B touches none of them. The only
        /// allowed transition here is the M5 working plan: surgically clear
        /// exactly the dirty flags the successful request represented, and
        /// only when the plan still belongs to this source. Plan, navigation,
        /// history, backend id remaps and unrelated flags are preserved.
        /// </summary>
        static bool TryApplyProjectionTransitions(MapEditorAdminM6BOperation operation, out string reason)
        {
            reason = null;
            var request = operation.request;
            if (request?.changes == null) return true;
            bool physics = false, colliders = false, animation = false;
            foreach (var change in request.changes)
            {
                if (change == null) continue;
                physics |= change.kind == WorkshopM6ChangeKind.SetPhysics;
                colliders |= change.kind == WorkshopM6ChangeKind.SetColliders;
                animation |= change.kind == WorkshopM6ChangeKind.ApplyAnimation;
            }
            if (!physics && !colliders && !animation) return true;
            var plan = MapEditorAdminM5State.LoadPlan();
            // No working plan means there is no M5 projection to reconcile —
            // any pending plan was owned and cleared by M6A reconciliation.
            if (plan == null) return true;
            if (!string.IsNullOrEmpty(plan.sourceScenePath) &&
                !string.Equals(plan.sourceScenePath, operation.sourcePath, StringComparison.Ordinal))
            {
                reason = "рабочий план M5 относится к другому источнику";
                return false;
            }
            if (physics) plan.physicsDirty = false;
            if (colliders) plan.colliderDirty = false;
            if (animation) plan.animationDirty = false;
            // plan.dirty is the umbrella flag for exactly these three flags —
            // recompute it so unrelated dirt stays visible.
            plan.dirty = plan.physicsDirty || plan.colliderDirty || plan.animationDirty;
            MapEditorAdminM5State.SavePlan(plan);
            return true;
        }

        static WorkshopM6ResumeGuardDecision ApproveServiceReplay(WorkshopM6ResumeGuardContext context)
        {
            var operation = Load();
            if (operation == null || !operation.handoffActive || operation.serviceRequest == null ||
                context?.receipt == null || context.request == null || context.inventory == null)
                return WorkshopM6ResumeGuardDecision.Deny("M6B approval state is missing.");
            if (context.receipt.operationId != operation.operationId ||
                context.request.operationId != operation.operationId ||
                context.request.command != operation.serviceRequest.command ||
                operation.serviceRequest.command is not (WorkshopM6ServiceCommand.ReloadSource or
                    WorkshopM6ServiceCommand.DiscardDraft))
                return WorkshopM6ResumeGuardDecision.Deny("Receipt identity or command does not match M6B approval.");
            if (!string.Equals(operation.commandFingerprint,
                    MapEditorAdminM6Recovery.ServiceFingerprint(context.request), StringComparison.Ordinal))
                return WorkshopM6ResumeGuardDecision.Deny("Stored service request changed after confirmation.");
            if (!string.Equals(operation.projectionFingerprint, ProjectionFingerprint(), StringComparison.Ordinal))
                return WorkshopM6ResumeGuardDecision.Deny("M6B projection inventory changed after confirmation.");
            if (!context.inventory.allowed || context.inventory.approvedNonterminal != 1)
                return WorkshopM6ResumeGuardDecision.Deny(context.inventory.reason ?? "Receipt inventory is ambiguous.");
            return WorkshopM6ResumeGuardDecision.Approve();
        }

        static void RejectBeforeWrite(MapEditorAdminM6BOperation operation, string reason)
        {
            operation.phase = MapEditorAdminM6BPhase.ReviewRejected;
            operation.handoffActive = true;
            operation.message = reason;
            operation.diff = null;
            operation.issues = new List<WorkshopM6Issue>();
            Save(operation);
            ReturnToVisualAdminPlayMode();
        }

        static void ReturnToVisualAdminPlayMode()
        {
            RestoreVisualAdminScene();
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                EditorApplication.EnterPlaymode();
        }

        static void RestoreVisualAdminScene()
        {
            string path = MapEditorAdminM1Bootstrap.ScenePath;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                path = MapEditorAdminM1Bootstrap.DefaultScenePath;
            if (System.IO.File.Exists(path))
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        }

        static string ResolveSourcePath()
        {
            if (MapEditorAdminM4Workspace.Active)
                return MapEditorAdminM4Workspace.AuthoringSourceScenePath;
            var visual = MapEditorAdminM1State.LoadVisual();
            if (!string.IsNullOrEmpty(visual?.scenePath)) return visual.scenePath;
            var m5 = MapEditorAdminM5State.LoadPlan();
            if (!string.IsNullOrEmpty(m5?.sourceScenePath)) return m5.sourceScenePath;
            return SceneManager.GetActiveScene().path;
        }

        static string SafeFileHash(string path)
        {
            try { return string.IsNullOrEmpty(path) ? "" : WorkshopPaths.FileHash(path); }
            catch { return ""; }
        }

        static bool HasOpenLegacyWorkshop() => EditorWindow.HasOpenInstances<WorldWorkshopWindow>();

        static bool TryComposeRequest(string origin, out WorkshopM6Request request,
            out string sourcePath, out string sourceHash, out string reason)
        {
            request = null;
            // Locals, not the out parameters: the Add() local function below
            // captures them and out parameters cannot be captured (CS1628).
            string path = ResolveSourcePath();
            string hash = SafeFileHash(path);
            sourcePath = path;
            sourceHash = hash;
            reason = null;
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(hash))
            {
                reason = "Не удалось определить сохранённый файл-источник.";
                return false;
            }
            if (EditorWindow.HasOpenInstances<WorldWorkshopWindow>())
            {
                reason = "Открыто отдельное окно World Workshop. Сначала закройте его.";
                return false;
            }
            if (!string.IsNullOrEmpty(MapEditorAdminM1State.PeekLegacy()))
            {
                reason = "Есть незавершённый переход в Legacy Workshop. Завершите его отдельно.";
                return false;
            }
            if (WorkshopTrials.Running || SessionState.GetBool("Workshop.ManualStart", false) ||
                MapEditorAdminM5State.TrialPresentation || MapEditorAdminM5State.LoadTrialRequest() != null)
            {
                reason = "Сначала завершите или отмените trial/manual start. M6B не меняет состояние симуляции.";
                return false;
            }

            var candidates = new List<WorkshopM6Request>();
            void Add(WorkshopM6Request candidate, string name)
            {
                if (candidate == null || candidate.changes == null || candidate.changes.Count == 0) return;
                if (!string.Equals(candidate.sourcePath, path, StringComparison.Ordinal) ||
                    !string.Equals(candidate.sourceHash, hash, StringComparison.Ordinal))
                    throw new InvalidOperationException(name + " указывает на другой источник или его версию.");
                candidates.Add(candidate);
            }

            try
            {
                var m1Pending = MapEditorAdminM1State.LoadPending();
                var m1Visual = MapEditorAdminM1State.LoadVisual();
                if (m1Pending != null) Add(MapEditorAdminM6Adapters.FromM1(m1Pending), "M1 pending");
                if (m1Visual != null && m1Visual.dirty)
                {
                    Add(MapEditorAdminM6Adapters.FromM1(new MapAdminPendingCommit
                    {
                        operationId = m1Pending?.operationId ?? Guid.NewGuid().ToString("N"),
                        scenePath = m1Visual.scenePath,
                        sourceHash = m1Visual.sourceHash,
                        targetId = m1Visual.targetId,
                        desiredPosition = m1Visual.desiredPosition
                    }), "M1 visual draft");
                }

                var m3Pending = MapEditorAdminM3State.LoadPending();
                var m3Draft = MapEditorAdminM3State.LoadDraft();
                if (m3Pending != null) Add(MapEditorAdminM6Adapters.FromM3(m3Pending, WorkshopM6SaveScope.Map), "M3 pending");
                if (m3Draft?.dirty == true) Add(MapEditorAdminM6Adapters.FromM3(m3Draft, WorkshopM6SaveScope.Map), "M3 draft");

                var m4Pending = MapEditorAdminM4State.LoadPending();
                var m4Draft = MapEditorAdminM4State.LoadDraft();
                if (MapEditorAdminM4State.LoadAction() != null)
                    throw new InvalidOperationException("M4 содержит отдельное сохранение/действие. Завершите его до M6 Save.");
                if (m4Pending != null) Add(MapEditorAdminM6Adapters.FromM4(m4Pending), "M4 pending");
                if (m4Draft?.dirty == true) Add(MapEditorAdminM6Adapters.FromM4(m4Draft), "M4 draft");
                if (MapEditorAdminM4Workspace.Active &&
                    !string.Equals(MapEditorAdminM4Workspace.AuthoringSourceScenePath, path,
                        StringComparison.Ordinal))
                    throw new InvalidOperationException("Активная M4 Workspace относится к другому файлу-источнику.");

                var m5Pending = MapEditorAdminM5State.LoadPending();
                var m5Plan = MapEditorAdminM5State.LoadPlan();
                if (m5Plan?.colliderPreview == true || m5Pending?.colliderPreview == true)
                    throw new InvalidOperationException("M5 Collider preview не является сохраняемым draft. Нажмите Apply или Cancel.");
                var catalogue = MapEditorAdminM5State.LoadCatalogue();
                if (catalogue != null &&
                    (!string.Equals(catalogue.sourceScenePath, path, StringComparison.Ordinal) ||
                     !string.Equals(catalogue.sourceSceneHash, hash, StringComparison.Ordinal)))
                    throw new InvalidOperationException("M5 catalogue устарел относительно текущего source.");
                if (m5Pending != null) Add(MapEditorAdminM6Adapters.FromM5(m5Pending), "M5 pending");
                if (M5HasChanges(m5Plan)) Add(MapEditorAdminM6Adapters.FromM5(m5Plan), "M5 plan");

                if (candidates.Count == 0)
                {
                    reason = "Нет M1–M5 изменений для сохранения.";
                    return false;
                }

                WorkshopM6SaveScope scope = candidates[0].scope;
                if (candidates.Any(x => x.scope != scope))
                    throw new InvalidOperationException("Одновременно есть изменения разных M6A scope. Ничего не объединено и не записано.");

                request = new WorkshopM6Request
                {
                    operationId = Guid.NewGuid().ToString("N"),
                    scope = scope,
                    sourcePath = path,
                    sourceHash = hash,
                    origin = string.IsNullOrEmpty(origin) ? "m6b" : "m6b:" + origin,
                    changes = new List<WorkshopM6ChangeEntry>(),
                    dependencies = new List<WorkshopSourceStamp>(),
                    targetIds = new List<string>()
                };
                var byChange = new Dictionary<string, WorkshopM6ChangeEntry>(StringComparer.Ordinal);
                var dependencyHashes = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var candidate in candidates)
                {
                    if (string.IsNullOrEmpty(request.targetId) && !string.IsNullOrEmpty(candidate.targetId))
                        request.targetId = candidate.targetId;
                    foreach (var id in candidate.targetIds ?? new List<string>())
                        if (!string.IsNullOrEmpty(id) && !request.targetIds.Contains(id)) request.targetIds.Add(id);
                    foreach (var dependency in candidate.dependencies ?? new List<WorkshopSourceStamp>())
                    {
                        if (dependency == null || string.IsNullOrEmpty(dependency.path)) continue;
                        if (dependencyHashes.TryGetValue(dependency.path, out var priorHash) && priorHash != dependency.hash)
                            throw new InvalidOperationException("M5 dependencies contain conflicting hashes for " + dependency.path);
                        if (!dependencyHashes.ContainsKey(dependency.path))
                        {
                            dependencyHashes.Add(dependency.path, dependency.hash);
                            request.dependencies.Add(new WorkshopSourceStamp { path = dependency.path, hash = dependency.hash });
                        }
                    }
                    foreach (var change in candidate.changes)
                    {
                        if (change == null) throw new InvalidOperationException("Один из M1–M5 адаптеров вернул пустое изменение.");
                        string key = change.kind + "|" + change.targetId + "|" + change.targetPath;
                        if (byChange.TryGetValue(key, out var prior))
                        {
                            if (prior.deleted != change.deleted || prior.payloadJson != change.payloadJson)
                                throw new InvalidOperationException("M1–M5 задают две разные правки для " + key + ". Операция остановлена.");
                            continue;
                        }
                        byChange.Add(key, change);
                        request.changes.Add(new WorkshopM6ChangeEntry
                        {
                            kind = change.kind,
                            targetId = change.targetId,
                            targetPath = change.targetPath,
                            deleted = change.deleted,
                            payloadJson = change.payloadJson
                        });
                    }
                }
                request.targetIds = request.targetIds.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
                request.dependencies = request.dependencies.OrderBy(x => x.path, StringComparer.Ordinal).ToList();
                if (request.changes.Count == 0)
                    throw new InvalidOperationException("M1–M5 inventory оказался пуст после проверки изменений.");
                return true;
            }
            catch (Exception e)
            {
                request = null;
                reason = e.Message;
                return false;
            }
        }

        static bool M5HasChanges(MapAdminM5Plan plan) => plan != null &&
            (plan.dirty || plan.physicsDirty || plan.colliderDirty || plan.animationDirty);

        static string ProjectionFingerprint()
        {
            var b = new StringBuilder(4096);
            b.Append(InventorySchema).Append('\n');
            Append(b, "m1.visual", MapEditorAdminM1State.LoadVisual());
            Append(b, "m1.pending", MapEditorAdminM1State.LoadPending());
            Append(b, "m1.legacy", MapEditorAdminM1State.PeekLegacy());
            Append(b, "m3.pending", MapEditorAdminM3State.LoadPending());
            Append(b, "m3.draft", MapEditorAdminM3State.LoadDraft());
            Append(b, "m4.pending", MapEditorAdminM4State.LoadPending());
            Append(b, "m4.draft", MapEditorAdminM4State.LoadDraft());
            Append(b, "m4.action", MapEditorAdminM4State.LoadAction());
            Append(b, "m4.workspace", MapEditorAdminM4Workspace.Load());
            Append(b, "m5.pending", MapEditorAdminM5State.LoadPending());
            Append(b, "m5.plan", MapEditorAdminM5State.LoadPlan());
            Append(b, "m5.catalogue", MapEditorAdminM5State.LoadCatalogue());
            Append(b, "m5.trial", MapEditorAdminM5State.LoadTrialRequest());
            b.Append("m5.trialPresentation=").Append(MapEditorAdminM5State.TrialPresentation).Append('\n');
            b.Append("m5.visualOverride=").Append(MapEditorAdminM5State.VisualSceneOverride ?? "").Append('\n');
            Append(b, "m2.catalogue", WorkshopCatalogue.instance);
            b.Append("trial.running=").Append(WorkshopTrials.Running).Append('\n');
            b.Append("trial.manual=").Append(SessionState.GetBool("Workshop.ManualStart", false)).Append('\n');
            b.Append("trial.request=").Append(SessionState.GetString("PolarityBrawl.Workshop.TrialRequest", "") ?? "").Append('\n');
            b.Append("document.source=").Append(WorkshopDocument.SourcePath ?? "").Append('\n');
            // The draft binds by path AND content identity: DiscardDraft deletes
            // this file and ReloadSource preserves it, so existence alone never
            // proves what the command will keep or purge.
            b.Append("document.draft=").Append(WorkshopDocument.DraftPath ?? "")
                .Append('|').Append(DraftContentIdentity()).Append('\n');
            b.Append("journal.revision=").Append(WorkshopJournal.Revision).Append('\n');
            b.Append("journal.state=").Append(WorkshopJournal.ExportState() ?? "").Append('\n');
            b.Append("animation.bank=").Append(WorkshopAnimation.ExportDraft() ?? "").Append('\n');
            var setup = EditorSceneManager.GetSceneManagerSetup();
            for (int i = 0; i < setup.Length; i++)
                b.Append("sceneSetup[").Append(i).Append("]=")
                    .Append(setup[i].path ?? "").Append('|')
                    .Append(setup[i].isLoaded).Append('|')
                    .Append(setup[i].isActive).Append('\n');
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                b.Append("loadedScene[").Append(i).Append("]=")
                    .Append(scene.path ?? "").Append('|')
                    .Append(scene.isLoaded).Append('|')
                    .Append(scene.isDirty).Append('\n');
            }
            var active = SceneManager.GetActiveScene();
            b.Append("activeScene=").Append(active.path ?? "").Append('|').Append(active.isDirty).Append('\n');
            return WorkshopPaths.Hash(b.ToString());
        }

        /// <summary>
        /// The recovery draft's content identity for the projection fingerprint:
        /// "absent" only when a not-found error proves the draft path does not
        /// resolve, the exact SHA-256 of its bytes, or "unreadable" whenever
        /// presence cannot be disproven but the bytes cannot be identified —
        /// denied access, a non-file entry at the path, a draft that vanishes
        /// after the presence proof, or a read/hash failure. File.Exists is
        /// never the absence proof: it also returns false on access, type and
        /// path errors. Unknown draft content is never silently "absent": the
        /// destructive commands act on this file, so ambiguous state must stay
        /// bound and must block their dispatch.
        /// </summary>
        static string DraftContentIdentity()
        {
            string path = WorkshopDocument.DraftPath;
            if (string.IsNullOrEmpty(path))
                return "absent";
            try
            {
                if ((System.IO.File.GetAttributes(path) & System.IO.FileAttributes.Directory) != 0)
                    return "unreadable";
            }
            catch (System.IO.FileNotFoundException) { return "absent"; }
            catch (System.IO.DirectoryNotFoundException) { return "absent"; }
            catch { return "unreadable"; }
            string hash;
            try { hash = WorkshopPaths.FileHash(path); }
            catch { return "unreadable"; }
            return string.IsNullOrEmpty(hash) || hash == "missing" ? "unreadable" : hash;
        }

        /// <summary>False only when a present draft cannot be identified.</summary>
        static bool DraftContentReadable() => DraftContentIdentity() != "unreadable";

        static void Append(StringBuilder builder, string name, object value)
        {
            builder.Append(name).Append('=')
                .Append(value == null ? "<null>" : JsonUtility.ToJson(value))
                .Append('\n');
        }

        /// <summary>
        /// The single authorized writer scope. Inside it the Workshop write
        /// lease admits the M6A backend write; outside it every write attempt
        /// while the handoff marker is durable is rejected by the neutral
        /// guard. Nested scopes throw.
        /// </summary>
        static WorkshopM6Result RunAuthorizedM6A(Func<WorkshopM6Result> action)
        {
            using (WorkshopWriteGuard.BackendWriteScope())
                return action();
        }

        static string ServiceEffects(WorkshopM6ServiceCommand command) => command switch
        {
            WorkshopM6ServiceCommand.ResetTest =>
                "Reset Test: сбросит только состояние тестовой сессии в Play Mode. Source и recovery draft не удаляются.",
            WorkshopM6ServiceCommand.ReloadSource =>
                "Reload Source: перезагружает сохранённый источник и ОЧИЩАЕТ устаревшие " +
                "in-memory проекции — M1 pending; M3 pending и draft; M4 pending, draft " +
                "и action; M5 pending — а также журнал правок и несохранённое состояние " +
                "открытой сцены. СОХРАНЯЕТ recovery draft и банк animation-драфтов. " +
                "Сохранённый файл-источник не перезаписывается — команда не сводится " +
                "к чтению источника.",
            WorkshopM6ServiceCommand.DiscardDraft =>
                "Discard Draft: очищает те же несохранённые проекции — M1 pending; " +
                "M3 pending и draft; M4 pending, draft и action; M5 pending; журнал " +
                "правок и несохранённое состояние открытой сцены — и дополнительно " +
                "УДАЛЯЕТ recovery draft и банк animation-драфтов. Сохранённый " +
                "файл-источник не изменяется. Запуск только с явным подтверждением purge.",
            WorkshopM6ServiceCommand.Recover =>
                "Recover: откроет отдельную восстановленную копию из recovery draft. Текущий source не заменяется.",
            _ => "Команда не выбрана."
        };

        /// <summary>
        /// The destructive-command confirmation text: exact effect statements
        /// plus the full §3.9 projection inventory, bound to the fingerprint
        /// captured after StopPreview. A drift since the last show prepends a
        /// fresh-review warning — the previous approval never carries over.
        /// </summary>
        static string ServiceConfirmationText(WorkshopM6ServiceCommand command,
            string fingerprint, bool refreshed)
        {
            var b = new StringBuilder(4096);
            if (refreshed)
                b.AppendLine("Состояние редактора изменилось после показа эффектов — " +
                    "прежнее подтверждение отменено. Просмотрите актуальный инвентарь " +
                    "и подтвердите заново.");
            b.AppendLine(ServiceEffects(command));
            b.AppendLine();
            b.AppendLine("ИНВЕНТАРЬ ПРОЕКЦИЙ (привязка " + ShortFingerprint(fingerprint) + "):");
            AppendServiceInventory(b, command);
            return b.ToString();
        }

        /// <summary>
        /// The full §3.9 inventory with actual current values/counts: every
        /// M1–M5 and editor projection the command can clear or affect, named
        /// with its fate under this exact command — what is cleared or purged
        /// and what survives.
        /// </summary>
        static void AppendServiceInventory(StringBuilder b, WorkshopM6ServiceCommand command)
        {
            bool purge = command == WorkshopM6ServiceCommand.DiscardDraft;
            var m1Pending = MapEditorAdminM1State.LoadPending();
            var m1Visual = MapEditorAdminM1State.LoadVisual();
            string m1Legacy = MapEditorAdminM1State.PeekLegacy();
            var m3Pending = MapEditorAdminM3State.LoadPending();
            var m3Draft = MapEditorAdminM3State.LoadDraft();
            var m4Pending = MapEditorAdminM4State.LoadPending();
            var m4Draft = MapEditorAdminM4State.LoadDraft();
            var m4Action = MapEditorAdminM4State.LoadAction();
            var m4Workspace = MapEditorAdminM4Workspace.Load();
            var m5Pending = MapEditorAdminM5State.LoadPending();
            var m5Plan = MapEditorAdminM5State.LoadPlan();
            var m5Catalogue = MapEditorAdminM5State.LoadCatalogue();
            var m5Trial = MapEditorAdminM5State.LoadTrialRequest();
            bool manualStart = SessionState.GetBool("Workshop.ManualStart", false);
            string trialMarker = SessionState.GetString("PolarityBrawl.Workshop.TrialRequest", "");
            bool trialsRunning = WorkshopTrials.Running;
            string draftIdentity = DraftContentIdentity();
            int bankEntries = AnimationBankEntries();

            b.AppendLine("ОЧИЩАЕТСЯ этой командой:");
            b.AppendLine("• M1 pending — " + Present(m1Pending));
            b.AppendLine("• M3 pending — " + Present(m3Pending) +
                         "; M3 draft — " + Present(m3Draft));
            b.AppendLine("• M4 pending — " + Present(m4Pending) +
                         "; M4 draft — " + Present(m4Draft) +
                         "; M4 action — " + Present(m4Action));
            b.AppendLine("• M5 pending — " + (m5Pending == null ? "нет" : "есть" + M5PlanFlags(m5Pending)));
            b.AppendLine("• Журнал правок — ревизия " + WorkshopJournal.Revision +
                         ", правок " + WorkshopJournal.Changes.Count +
                         ", операций " + WorkshopJournal.Operations.Count);
            var loaded = new List<string>();
            var dirtyOther = new List<string>();
            string sourceScene = ResolveSourcePath();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                string sceneName = string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;
                loaded.Add(sceneName + (scene.isDirty ? " (dirty)" : ""));
                if (scene.isDirty &&
                    !string.Equals(scene.path, sourceScene, StringComparison.Ordinal))
                    dirtyOther.Add(sceneName);
            }
            b.AppendLine("• Несохранённое состояние открытой сцены источника — " +
                "перезагружается из сохранённого файла и теряется. Загруженные сцены: " +
                (loaded.Count == 0 ? "нет" : string.Join(", ", loaded)));

            b.AppendLine(purge ? "УДАЛЯЕТСЯ этой командой:" : "СОХРАНЯЕТСЯ этой командой:");
            b.AppendLine("• Recovery draft — " + (draftIdentity == "absent"
                ? "нет"
                : draftIdentity == "unreadable"
                    ? "НЕ ЧИТАЕТСЯ (" + WorkshopDocument.DraftPath +
                      ") — заблокирует команду"
                    : "есть (" + WorkshopDocument.DraftPath +
                      ", sha256=" + draftIdentity + ")"));
            b.AppendLine("• Банк animation-драфтов (Workshop.Animation.Drafts.v2) — " +
                (bankEntries < 0 ? "не читается" : bankEntries + " записей"));

            b.AppendLine("НЕ ОЧИЩАЕТСЯ и НЕ ИЗМЕНЯЕТСЯ командой:");
            b.AppendLine("• M1 visual — " + (m1Visual == null ? "нет" :
                "есть" + (m1Visual.dirty ? ", dirty" : "")));
            b.AppendLine("• M4 Workspace — " + (m4Workspace == null ? "нет" :
                "активна: " + (m4Workspace.sourceScenePath ?? "?")));
            b.AppendLine("• M5 Plan — " + (m5Plan == null ? "нет" : "есть" + M5PlanFlags(m5Plan)) +
                "; M5 Catalogue — " + (m5Catalogue == null ? "нет" :
                (m5Catalogue.objects?.Count ?? 0) + " объектов"));
            b.AppendLine("• M5 TrialPresentation — " +
                (MapEditorAdminM5State.TrialPresentation ? "включено" : "нет") +
                "; VisualSceneOverride — " +
                (string.IsNullOrEmpty(MapEditorAdminM5State.VisualSceneOverride) ? "нет" : "есть"));
            b.AppendLine("• M2 catalogue — " +
                (WorkshopCatalogue.instance?.entries?.Count ?? 0) + " записей");
            b.AppendLine("• WorkshopDocument.SourcePath — " +
                (string.IsNullOrEmpty(WorkshopDocument.SourcePath) ? "нет" : WorkshopDocument.SourcePath));
            b.AppendLine("• Сохранённый файл-источник — не изменяется ни одной командой");

            b.AppendLine("БЛОКИРУЮЩИЕ МАРКЕРЫ (сохраняются для явного разрешения):");
            b.AppendLine("• M1 Legacy — " + (string.IsNullOrEmpty(m1Legacy)
                ? "нет" : "УСТАНОВЛЕН: " + m1Legacy));
            b.AppendLine("• World Workshop fallback window — " +
                (HasOpenLegacyWorkshop() ? "ОТКРЫТО" : "нет"));
            b.AppendLine("• Workshop.ManualStart — " + manualStart);
            b.AppendLine("• PolarityBrawl.Workshop.TrialRequest — " +
                (string.IsNullOrEmpty(trialMarker) ? "нет" : "есть"));
            b.AppendLine("• M5 trial-request — " + Present(m5Trial));
            b.AppendLine("• Trials running — " + trialsRunning);
            b.AppendLine("• Другие dirty загруженные сцены — " + (dirtyOther.Count == 0
                ? "нет"
                : string.Join(", ", dirtyOther) +
                  " — заблокируют команду (M6A RejectedSimulationState)"));

            b.AppendLine("КВИТАНЦИИ M6A/M6B (полный инвентарь):");
            try
            {
                var receipts = MapEditorAdminM6ResumeGuard.ScanReceiptInventory(null);
                int pending;
                try { pending = MapEditorAdminM6.Pending()?.Count ?? 0; }
                catch { pending = -1; }
                b.AppendLine("• Записей в хранилище — " + receipts.scanned +
                    "; terminal Completed — " + receipts.terminalCompleted +
                    "; незавершённых — " + (pending < 0 ? "неизвестно" : pending.ToString()));
                if (receipts.entries != null && receipts.entries.Count > 0)
                    foreach (var entry in receipts.entries)
                        b.AppendLine("• " + ReceiptSummaryLine(entry));
                else if (receipts.scanned == 0)
                    b.AppendLine("• Квитанций в хранилище нет.");
                b.AppendLine("• Вердикт инвентаря — " + (receipts.allowed ? "чисто" :
                    "БЛОК: " + (receipts.reason ?? "?") +
                    (string.IsNullOrEmpty(receipts.blockedBy) ? "" : " [" + receipts.blockedBy + "]")));
            }
            catch (Exception e)
            {
                b.AppendLine("• Инвентарь квитанций недоступен — БЛОК: " + e.Message);
            }
            var lastStatus = MapEditorAdminM6.LoadStatus();
            b.AppendLine("• Последний статус M6A (SessionState) — " + (lastStatus == null ? "нет" :
                lastStatus.operationId + " / " + lastStatus.status + " / " + lastStatus.phase));
        }

        /// <summary>
        /// Set markers that block a destructive handoff and must be preserved
        /// for explicit resolution — never cleared by M6B on the user's behalf.
        /// </summary>
        static string BlockingServiceMarker()
        {
            // A draft whose content cannot be identified is ambiguous state:
            // the command would purge or preserve it without knowing what it
            // holds — refuse and keep the file for explicit resolution.
            if (!DraftContentReadable())
                return "ЗАПУСК ЗАБЛОКИРОВАН: recovery draft существует, но его " +
                    "содержимое не читается. Команда не запущена; файл сохранён: " +
                    WorkshopDocument.DraftPath;
            if (!string.IsNullOrEmpty(MapEditorAdminM1State.PeekLegacy()))
                return "ЗАПУСК ЗАБЛОКИРОВАН: установлен флаг M1 Legacy — завершите " +
                    "переход в Legacy Workshop отдельно. Маркер сохраняется.";
            if (HasOpenLegacyWorkshop())
                return "ЗАПУСК ЗАБЛОКИРОВАН: открыто окно World Workshop fallback — " +
                    "закройте его. M6B не защищает его записи.";
            if (SessionState.GetBool("Workshop.ManualStart", false))
                return "ЗАПУСК ЗАБЛОКИРОВАН: установлен Workshop.ManualStart — завершите " +
                    "или отмените manual start. Маркер сохраняется.";
            if (!string.IsNullOrEmpty(SessionState.GetString("PolarityBrawl.Workshop.TrialRequest", "")))
                return "ЗАПУСК ЗАБЛОКИРОВАН: установлен PolarityBrawl.Workshop.TrialRequest — " +
                    "завершите или отмените trial-запрос. Маркер сохраняется.";
            if (MapEditorAdminM5State.LoadTrialRequest() != null)
                return "ЗАПУСК ЗАБЛОКИРОВАН: есть M5 trial-request — завершите или " +
                    "отмените его. Маркер сохраняется.";
            if (WorkshopTrials.Running)
                return "ЗАПУСК ЗАБЛОКИРОВАН: выполняется trial — дождитесь завершения " +
                    "или отмените его.";
            // A dirty loaded scene other than the resolved source fails at M6A
            // with RejectedSimulationState — refuse early and keep it preserved.
            string sourceScene = ResolveSourcePath();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded || !scene.isDirty) continue;
                if (!string.IsNullOrEmpty(sourceScene) &&
                    string.Equals(scene.path, sourceScene, StringComparison.Ordinal)) continue;
                return "ЗАПУСК ЗАБЛОКИРОВАН: загруженная сцена имеет несохранённые " +
                    "изменения — " + (string.IsNullOrEmpty(scene.path) ? scene.name : scene.path) +
                    ". Сохраните её или закройте. Состояние сцены сохраняется.";
            }
            return null;
        }

        static string M5PlanFlags(MapAdminM5Plan plan)
        {
            if (plan == null) return "";
            var flags = new List<string>();
            if (plan.dirty) flags.Add("dirty");
            if (plan.physicsDirty) flags.Add("physics");
            if (plan.colliderDirty) flags.Add("collider");
            if (plan.animationDirty) flags.Add("animation");
            return flags.Count == 0 ? "" : " (" + string.Join(", ", flags) + ")";
        }

        /// <summary>
        /// One confirmation line per classified receipt entry: identity, the
        /// kind/command, phase/status, terminal/reconciled, the request
        /// fingerprint, and every stored verification/source hash or recovery
        /// path the receipt carries. Values come from the shared classifier's
        /// safe typed summary — M6B never parses receipt payloads.
        /// </summary>
        static string ReceiptSummaryLine(WorkshopM6ReceiptSummary entry)
        {
            if (entry == null) return "<пустая запись>";
            var s = new StringBuilder(320);
            s.Append(entry.operationId ?? "?");
            s.Append(" — ").Append(entry.kind);
            if (entry.hasCommand) s.Append('/').Append(entry.command);
            if (entry.approvedNonterminal) s.Append(" [подтверждённая команда]");
            s.Append("; фаза ").Append(entry.phase)
                .Append(", статус ").Append(entry.status)
                .Append(", terminal=").Append(entry.terminal)
                .Append(", reconciled=").Append(entry.reconciled);
            s.Append("; fingerprint=").Append(ShortFingerprint(entry.requestFingerprint));
            var details = new List<string>();
            if (!string.IsNullOrEmpty(entry.sourcePath))
                details.Add("source=" + entry.sourcePath);
            if (!string.IsNullOrEmpty(entry.sourceHashBefore))
                details.Add("srcBefore=" + ShortFingerprint(entry.sourceHashBefore));
            if (!string.IsNullOrEmpty(entry.sourceHashAfter))
                details.Add("srcAfter=" + ShortFingerprint(entry.sourceHashAfter));
            if (!string.IsNullOrEmpty(entry.writtenHashBefore))
                details.Add("written=" + ShortFingerprint(entry.writtenHashBefore));
            if (!string.IsNullOrEmpty(entry.savedHashAfter))
                details.Add("saved=" + ShortFingerprint(entry.savedHashAfter));
            if (!string.IsNullOrEmpty(entry.diffFingerprint))
                details.Add("diff=" + ShortFingerprint(entry.diffFingerprint));
            if (!string.IsNullOrEmpty(entry.verificationFingerprint))
                details.Add("verify=" + ShortFingerprint(entry.verificationFingerprint));
            if (!string.IsNullOrEmpty(entry.recoveredPath))
                details.Add("recovery=" + entry.recoveredPath);
            if (details.Count > 0) s.Append("; ").Append(string.Join(", ", details));
            return s.ToString();
        }

        static string Present(object value) => value == null ? "нет" : "есть";

        static string ShortFingerprint(string value) => string.IsNullOrEmpty(value)
            ? "—" : value.Substring(0, Math.Min(16, value.Length));

        [Serializable]
        sealed class AnimationBankPeek { public List<AnimationBankEntryPeek> entries = new(); }
        [Serializable]
        sealed class AnimationBankEntryPeek { public string identity; }

        static int AnimationBankEntries()
        {
            try
            {
                var peek = JsonUtility.FromJson<AnimationBankPeek>(WorkshopAnimation.ExportDraft());
                return peek?.entries?.Count ?? -1;
            }
            catch { return -1; }
        }
    }
}
