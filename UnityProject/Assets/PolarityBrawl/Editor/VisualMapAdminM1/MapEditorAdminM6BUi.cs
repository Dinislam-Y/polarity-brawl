using System;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace PolarityBrawl.VisualMapAdminM1.Editor
{
    /// <summary>uGUI route for M6B, hosted by the already existing Visual Admin Canvas.</summary>
    public static class MapEditorAdminM6BUi
    {
        static RectTransform overlay;
        static RectTransform panel;
        static TMP_Text bodyText;
        static Button saveButton;
        static Button applyButton;
        static Button cancelButton;
        static Button confirmButton;
        static Button resultButton;
        static Button refreshButton;
        static Button resumeButton;
        static Button reloadButton;
        static Button discardButton;
        static Button recoverButton;
        static Button resetButton;
        static Button openButton;
        static Button closeButton;
        static double lastRefresh;
        static string localStatus;
        static bool shown;

        public static void Bind()
        {
            if (!EditorApplication.isPlaying) return;
            var canvas = GameObject.Find("Visual Admin Canvas")?.GetComponent<Canvas>();
            if (canvas == null) return;
            EnsureOpenButton(canvas);
            if (overlay == null) BuildOverlay(canvas);
            Refresh();
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        public static void ShowPanel()
        {
            if (!EditorApplication.isPlaying) return;
            Bind();
            shown = true;
            if (overlay != null) overlay.gameObject.SetActive(true);
            Refresh();
        }

        public static void ClosePanel()
        {
            shown = false;
            if (overlay != null) overlay.gameObject.SetActive(false);
        }

        public static void SetStatus(string message)
        {
            localStatus = message;
            if (EditorApplication.isPlaying && overlay == null) Bind();
            Refresh();
        }

        public static void Refresh()
        {
            if (overlay == null || !EditorApplication.isPlaying) return;
            var operation = MapEditorAdminM6BCoordinator.Current;
            bool hasActiveOperation = operation != null && operation.handoffActive;
            bool confirming = operation?.phase == MapEditorAdminM6BPhase.ConfirmingService;
            bool review = operation?.phase == MapEditorAdminM6BPhase.ReviewReady;
            bool rejected = operation?.phase == MapEditorAdminM6BPhase.ReviewRejected;
            bool locked = operation?.phase == MapEditorAdminM6BPhase.ReceiptLocked;
            bool result = operation?.phase == MapEditorAdminM6BPhase.ResultReady;

            overlay.gameObject.SetActive(shown || hasActiveOperation || confirming || locked || result);
            if (!overlay.gameObject.activeSelf) return;

            string currentPath = operation?.sourcePath ?? MapEditorAdminM6BCoordinator.SourcePathForUi();
            string currentHash = operation?.sourceHash ?? MapEditorAdminM6BCoordinator.SourceHashForUi();
            var sb = new StringBuilder(2048);
            sb.AppendLine("POLARITY BRAWL  /  M6B SAVE & RECOVERY");
            sb.AppendLine("Экран работает через существующий Canvas и проверенный M6A backend.");
            sb.AppendLine("Источник: " + (string.IsNullOrEmpty(currentPath) ? "не определён" : currentPath));
            sb.AppendLine("Staged source hash (вход запроса, не итог M6A): " + Short(currentHash));
            sb.AppendLine("Writer: " + (operation?.writerOwner ?? "M6A transaction lease") + "  ·  другой writer не вызывается");
            sb.AppendLine("Состояние: " + (operation == null ? "готово к проверке" : PhaseLabel(operation.phase)));
            sb.AppendLine();

            if (operation?.request != null)
            {
                sb.AppendLine("ОБЛАСТЬ: " + operation.request.scope);
                sb.AppendLine("ОПЕРАЦИЯ: " + operation.operationId);
                sb.AppendLine("ИЗМЕНЕНИЙ: " + (operation.request.changes?.Count ?? 0));
            }
            if (operation?.message != null) sb.AppendLine("РЕЗУЛЬТАТ: " + operation.message);
            if (!string.IsNullOrEmpty(localStatus)) sb.AppendLine("СООБЩЕНИЕ: " + localStatus);

            if (confirming)
            {
                sb.AppendLine();
                sb.AppendLine("ПОДТВЕРДИТЕ КОМАНДУ");
                sb.AppendLine(operation.message);
            }
            else if (review)
            {
                sb.AppendLine();
                sb.AppendLine("ПРЕДВАРИТЕЛЬНЫЙ ПРОСМОТР M6A  ·  источник ещё не записан");
                sb.AppendLine("Diff fingerprint: " + Short(operation.reviewFingerprint));
                sb.AppendLine("────────────────────────────────────────────────────────");
                if (operation.diff?.rows != null)
                {
                    foreach (var row in operation.diff.rows)
                    {
                        if (row == null) continue;
                        sb.Append(row.kind).Append("  ").Append(row.objectKey).Append("  ")
                            .Append(row.field).AppendLine();
                        sb.Append("  было: ").AppendLine(Clip(row.before));
                        sb.Append("  станет: ").AppendLine(Clip(row.after));
                    }
                }
                else sb.AppendLine("M6A не вернул diff.");
            }
            else if (operation?.issues != null && operation.issues.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("ПРОВЕРКИ M6A");
                foreach (var issue in operation.issues)
                    if (issue != null) sb.AppendLine("• " + issue.field + ": " + issue.message);
            }
            if (operation?.result != null)
            {
                var r = operation.result;
                sb.AppendLine();
                sb.AppendLine("M6A: " + r.status + " / " + r.phase +
                              " / " + r.errorCode);
                sb.AppendLine(r.message ?? "");
                sb.AppendLine("Receipt: " + (r.reconciled ? "сверена" : "не подтверждена"));
                AppendResultHash(sb, "sourceHashBefore", r.sourceHashBefore);
                AppendResultHash(sb, "sourceHashAfter", r.sourceHashAfter);
                AppendResultHash(sb, "writtenHashBefore", r.writtenHashBefore);
                AppendResultHash(sb, "savedHashAfter", r.savedHashAfter);
                AppendResultHash(sb, "diffFingerprint", r.diffFingerprint);
                AppendResultHash(sb, "verificationFingerprint", r.verificationFingerprint);
                AppendResultHash(sb, "requestFingerprint", r.requestFingerprint);
                if (!string.IsNullOrEmpty(r.recoveredPath))
                    sb.AppendLine("recoveredPath: " + r.recoveredPath);
            }

            bodyText.text = sb.ToString();
            saveButton.gameObject.SetActive(!hasActiveOperation && !confirming && !result);
            reloadButton.gameObject.SetActive(!hasActiveOperation && !confirming && !result);
            discardButton.gameObject.SetActive(!hasActiveOperation && !confirming && !result);
            recoverButton.gameObject.SetActive(!hasActiveOperation && !confirming && !result);
            resetButton.gameObject.SetActive(!hasActiveOperation && !confirming && !result);
            applyButton.gameObject.SetActive(review);
            cancelButton.gameObject.SetActive(review || rejected || confirming);
            confirmButton.gameObject.SetActive(confirming);
            refreshButton.gameObject.SetActive(locked);
            // Resume shows only while a fresh exact StatusOf proves the same
            // nonterminal resumable receipt — never a blind Resume.
            resumeButton.gameObject.SetActive(locked &&
                MapEditorAdminM6BCoordinator.HasResumableStoredReceipt(operation));
            resultButton.gameObject.SetActive(result);
            closeButton.gameObject.SetActive(shown && !hasActiveOperation && !confirming && !locked && !result);
            ApplyTextHeight();
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying || overlay == null) return;
            if (EditorApplication.timeSinceStartup - lastRefresh < .2d) return;
            lastRefresh = EditorApplication.timeSinceStartup;
            Refresh();
        }

        static void EnsureOpenButton(Canvas canvas)
        {
            if (openButton == null)
            {
                var existing = canvas.transform.Find("M6B Open") as RectTransform;
                if (existing != null) openButton = existing.GetComponent<Button>();
            }
            if (openButton == null)
                openButton = CreateButton(canvas.transform, "M6B Open", "M6 SAVE", new Vector2(.925f, .15f),
                    new Vector2(.995f, .85f), new Color(.08f, .47f, .55f, 1f));
            openButton.onClick.RemoveAllListeners();
            openButton.onClick.AddListener(() =>
            {
                if (shown) ClosePanel();
                else ShowPanel();
            });
        }

        static void BuildOverlay(Canvas canvas)
        {
            var font = Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            if (font == null) throw new InvalidOperationException("Approved UI font is missing.");
            var root = new GameObject("M6B Recovery Overlay", typeof(RectTransform), typeof(Image));
            overlay = root.GetComponent<RectTransform>();
            overlay.SetParent(canvas.transform, false);
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.offsetMin = Vector2.zero;
            overlay.offsetMax = Vector2.zero;
            root.GetComponent<Image>().color = new Color(.008f, .012f, .022f, .74f);
            root.GetComponent<Image>().raycastTarget = true;

            var panelObject = new GameObject("M6B Panel", typeof(RectTransform), typeof(Image));
            panel = panelObject.GetComponent<RectTransform>();
            panel.SetParent(overlay, false);
            panel.anchorMin = new Vector2(.055f, .055f);
            panel.anchorMax = new Vector2(.945f, .945f);
            panel.offsetMin = Vector2.zero;
            panel.offsetMax = Vector2.zero;
            panelObject.GetComponent<Image>().color = new Color(.035f, .047f, .067f, .99f);
            panelObject.GetComponent<Image>().raycastTarget = true;

            var header = CreateText(panel, "M6B Header", "M6B SAVE & RECOVERY", font, 24,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft,
                new Vector2(.035f, .87f), new Vector2(.82f, .97f));
            header.color = new Color(.45f, .93f, 1f);
            closeButton = CreateButton(panel, "M6B Close Panel", "ЗАКРЫТЬ ЭКРАН",
                new Vector2(.82f, .89f), new Vector2(.965f, .96f), new Color(.16f, .23f, .34f, 1f));
            closeButton.onClick.AddListener(ClosePanel);

            var viewport = new GameObject("M6B Scroll Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
            var viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.SetParent(panel, false);
            viewportRect.anchorMin = new Vector2(.035f, .19f);
            viewportRect.anchorMax = new Vector2(.965f, .85f);
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = Vector2.zero;
            viewport.GetComponent<Image>().color = new Color(.018f, .024f, .038f, .95f);
            viewport.GetComponent<Image>().raycastTarget = true;
            viewport.GetComponent<Mask>().showMaskGraphic = true;

            var contentObject = new GameObject("M6B Scroll Content", typeof(RectTransform), typeof(ContentSizeFitter));
            var content = contentObject.GetComponent<RectTransform>();
            content.SetParent(viewportRect, false);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(.5f, 1);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            contentObject.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            bodyText = CreateText(content, "M6B Details", "", font, 16,
                FontStyles.Normal, TextAlignmentOptions.TopLeft,
                Vector2.zero, Vector2.one);
            bodyText.enableWordWrapping = true;
            bodyText.richText = true;
            bodyText.margin = new Vector4(18, 14, 18, 16);
            bodyText.alignment = TextAlignmentOptions.TopLeft;
            bodyText.raycastTarget = false;
            var bodyRect = bodyText.rectTransform;
            bodyRect.anchorMin = new Vector2(0, 1);
            bodyRect.anchorMax = new Vector2(1, 1);
            bodyRect.pivot = new Vector2(.5f, 1);
            bodyRect.anchoredPosition = Vector2.zero;

            var scroll = viewport.AddComponent<ScrollRect>();
            scroll.viewport = viewportRect;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 42;

            saveButton = CreateButton(panel, "M6B Start Save", "ПРОВЕРИТЬ И СОХРАНИТЬ",
                new Vector2(.035f, .065f), new Vector2(.27f, .15f), new Color(.07f, .43f, .53f, 1f));
            saveButton.onClick.AddListener(() => MapEditorAdminM6BCoordinator.RequestSaveFromPlay("m6b-panel"));
            applyButton = CreateButton(panel, "M6B Apply", "ПРИМЕНИТЬ", new Vector2(.72f, .065f),
                new Vector2(.84f, .15f), new Color(.08f, .52f, .34f, 1f));
            applyButton.onClick.AddListener(MapEditorAdminM6BCoordinator.ApplyReviewedRequest);
            cancelButton = CreateButton(panel, "M6B Cancel", "ОТМЕНИТЬ", new Vector2(.85f, .065f),
                new Vector2(.965f, .15f), new Color(.37f, .18f, .22f, 1f));
            cancelButton.onClick.AddListener(() =>
            {
                var current = MapEditorAdminM6BCoordinator.Current;
                if (current?.phase == MapEditorAdminM6BPhase.ConfirmingService)
                    MapEditorAdminM6BCoordinator.CancelServiceConfirmation();
                else MapEditorAdminM6BCoordinator.CancelReview();
            });
            confirmButton = CreateButton(panel, "M6B Confirm", "ПОДТВЕРЖДАЮ КОМАНДУ",
                new Vector2(.48f, .065f), new Vector2(.72f, .15f), new Color(.65f, .36f, .08f, 1f));
            confirmButton.onClick.AddListener(MapEditorAdminM6BCoordinator.ConfirmServiceCommand);
            refreshButton = CreateButton(panel, "M6B Refresh Receipt", "ПРОВЕРИТЬ КВИТАНЦИЮ",
                new Vector2(.55f, .065f), new Vector2(.82f, .15f), new Color(.18f, .29f, .42f, 1f));
            refreshButton.onClick.AddListener(MapEditorAdminM6BCoordinator.RefreshResult);
            resumeButton = CreateButton(panel, "M6B Resume Receipt", "M6A RESUME",
                new Vector2(.29f, .065f), new Vector2(.54f, .15f), new Color(.3f, .24f, .42f, 1f));
            resumeButton.onClick.AddListener(MapEditorAdminM6BCoordinator.RequestLockedResume);
            resultButton = CreateButton(panel, "M6B Close Result", "ЗАКРЫТЬ", new Vector2(.85f, .065f),
                new Vector2(.965f, .15f), new Color(.12f, .33f, .35f, 1f));
            resultButton.onClick.AddListener(MapEditorAdminM6BCoordinator.AcknowledgeCompletedResult);

            reloadButton = CreateButton(panel, "M6B Reload Source", "RELOAD SOURCE",
                new Vector2(.29f, .065f), new Vector2(.45f, .15f), new Color(.16f, .23f, .34f, 1f));
            reloadButton.onClick.AddListener(() => MapEditorAdminM6BCoordinator.BeginServiceConfirmation(WorkshopM6ServiceCommand.ReloadSource));
            discardButton = CreateButton(panel, "M6B Discard Draft", "DISCARD DRAFT",
                new Vector2(.46f, .065f), new Vector2(.62f, .15f), new Color(.44f, .2f, .14f, 1f));
            discardButton.onClick.AddListener(() => MapEditorAdminM6BCoordinator.BeginServiceConfirmation(WorkshopM6ServiceCommand.DiscardDraft));
            recoverButton = CreateButton(panel, "M6B Recover", "RECOVER",
                new Vector2(.63f, .065f), new Vector2(.76f, .15f), new Color(.21f, .32f, .23f, 1f));
            recoverButton.onClick.AddListener(() => MapEditorAdminM6BCoordinator.BeginServiceConfirmation(WorkshopM6ServiceCommand.Recover));
            resetButton = CreateButton(panel, "M6B Reset Test", "RESET TEST",
                new Vector2(.77f, .065f), new Vector2(.84f, .15f), new Color(.17f, .23f, .3f, 1f));
            resetButton.onClick.AddListener(() => MapEditorAdminM6BCoordinator.BeginServiceConfirmation(WorkshopM6ServiceCommand.ResetTest));
            root.SetActive(false);
        }

        static void ApplyTextHeight()
        {
            if (bodyText == null) return;
            Canvas.ForceUpdateCanvases();
            float width = bodyText.rectTransform.rect.width;
            Vector2 preferred = bodyText.GetPreferredValues(bodyText.text, width, 0);
            bodyText.rectTransform.sizeDelta = new Vector2(0, Mathf.Max(240, preferred.y + 34));
            Canvas.ForceUpdateCanvases();
        }

        static TMP_Text CreateText(Transform parent, string name, string value, TMP_FontAsset font,
            float size, FontStyles style, TextAlignmentOptions alignment,
            Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var text = go.GetComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = new Color(.88f, .92f, .98f);
            text.alignment = alignment;
            text.enableWordWrapping = true;
            text.text = value;
            text.raycastTarget = false;
            return text;
        }

        static Button CreateButton(Transform parent, string name, string label,
            Vector2 min, Vector2 max, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = true;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = Color.Lerp(color, Color.white, .18f);
            colors.pressedColor = Color.Lerp(color, Color.black, .2f);
            colors.disabledColor = new Color(color.r, color.g, color.b, .42f);
            button.colors = colors;
            var font = Resources.Load<TMP_FontAsset>("ApprovedUIFont/Scalable");
            var text = CreateText(go.transform, name + " Label", label, font, 14,
                FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one);
            text.margin = new Vector4(4, 2, 4, 2);
            return button;
        }

        static string PhaseLabel(MapEditorAdminM6BPhase phase) => phase switch
        {
            MapEditorAdminM6BPhase.ConfirmingService => "ожидает подтверждения",
            MapEditorAdminM6BPhase.PreflightAfterStage => "проверка до показа diff",
            MapEditorAdminM6BPhase.ReviewReady => "diff готов к просмотру",
            MapEditorAdminM6BPhase.ReviewRejected => "проверка остановлена до записи",
            MapEditorAdminM6BPhase.PreflightAfterApply => "повторная проверка перед записью",
            MapEditorAdminM6BPhase.ServiceDispatch => "подтверждённая команда M6A",
            MapEditorAdminM6BPhase.ResumeVerify => "проверка квитанции для M6A Resume",
            MapEditorAdminM6BPhase.ReceiptLocked => "квитанция не подтверждена; изменения заблокированы",
            MapEditorAdminM6BPhase.ResultReady => "завершено и сверено",
            _ => "готово"
        };

        static void AppendResultHash(StringBuilder sb, string name, string value)
        {
            if (!string.IsNullOrEmpty(value)) sb.AppendLine(name + ": " + Short(value));
        }

        static string Short(string value) => string.IsNullOrEmpty(value)
            ? "—" : value.Substring(0, Math.Min(16, value.Length));

        static string Clip(string value)
        {
            if (string.IsNullOrEmpty(value)) return "—";
            value = value.Replace("\n", " ").Replace("\r", " ");
            return value.Length > 180 ? value.Substring(0, 177) + "..." : value;
        }
    }
}
