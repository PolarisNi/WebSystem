using System.Text;

namespace WebSystem.Tests;

public sealed class DocumentSignalRAndMentionTests
{
    [Fact]
    public void ProgramRegistersSignalRDocumentHub()
    {
        var program = ReadRepoFile("source", "Program.cs");

        Assert.Contains("builder.Services.AddSignalR()", program);
        Assert.Contains("app.MapHub<DocumentHub>(\"/hubs/documents\")", program);
    }

    [Fact]
    public void DocumentPageLoadsSignalRAndMentionSurfaces()
    {
        var page = ReadRepoFile("source", "Pages", "Document.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("~/lib/signalr/signalr.min.js", page);
        Assert.Contains("data-sheet-mention-picker", page);
        Assert.Contains("data-sheet-user-card", page);
        Assert.Contains("data-sheet-collaboration", page);
        Assert.Contains("data-sheet-collaboration-close", page);
        Assert.Contains("data-sheet-collaboration hidden", page);
        Assert.Contains("new signalR.HubConnectionBuilder()", scripts);
        Assert.Contains("ReceiveCellEditing", scripts);
        Assert.Contains("ReceiveWorkbookSaved", scripts);
        Assert.Contains("showCollaborationPanel", scripts);
        Assert.Contains("hideCollaborationPanel", scripts);
        Assert.Contains("collaborationDismissTimer", scripts);
        Assert.Contains("data-sheet-collaboration-close", scripts);
        Assert.Contains("writeSheetCellValue", scripts);
        Assert.Contains("cellValue.ct = cellValue.ct || { fa: \"General\", t: \"g\" }", scripts);
        Assert.Contains("positionFloatingPanelNearCell", scripts);
        Assert.Contains("editorBox.getBoundingClientRect()", scripts);
        Assert.Contains("syncLuckysheetEditors", scripts);
        Assert.Contains("blurHiddenLuckysheetEditors", scripts);
        Assert.Contains("isHiddenLuckysheetEditorTarget", scripts);
        Assert.Contains("event.data === \"@\"", scripts);
        Assert.Contains("hideMentionFloaters", scripts);
        Assert.Contains("const mentionName = user.displayName || user.userName;", scripts);
        Assert.Contains("const visibleText = `@${mentionName}`;", scripts);
        Assert.DoesNotContain("const visibleText = `@${initialFor(user.displayName, user.userName)} ${user.displayName}`;", scripts);
        Assert.Contains(".sheet-mention-picker", styles);
        Assert.Contains(".sheet-cell-floating-panel", styles);
        Assert.Contains(".sheet-collaboration-panel", styles);
        Assert.Contains(".sheet-collaboration-panel[hidden]", styles);
        Assert.Contains(".sheet-collaboration-close", styles);
    }

    [Fact]
    public void DocumentHeaderShowsSimplePermissionAndSaveButtonFeedback()
    {
        var page = ReadRepoFile("source", "Pages", "Document.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("Model.CanEdit ? \"可编辑\" : \"仅浏览\"", page);
        Assert.DoesNotContain("支持公式", page);
        Assert.DoesNotContain("多 Sheet", page);
        Assert.DoesNotContain("data-save-status", page);
        Assert.Contains("showSaveButtonState", scripts);
        Assert.Contains("resetSaveButtonState", scripts);
        Assert.Contains("saveButtonStateTimer", scripts);
        Assert.Contains("保存成功", scripts);
        Assert.Contains("保存失败", scripts);
        Assert.Contains("2000", scripts);
        Assert.Contains("saveWorkbook(false).catch(error =>", scripts);
        Assert.Contains(".save-state-success", styles);
        Assert.Contains(".save-state-error", styles);
        Assert.DoesNotContain(".sheet-save-status", styles);
    }

    [Fact]
    public void DatabaseAndWorkspaceSupportDocumentMentions()
    {
        var initializer = ReadRepoFile("source", "Data", "DbInitializer.cs");
        var service = ReadRepoFile("source", "Services", "WorkspaceService.cs");

        Assert.Contains("CREATE TABLE DocumentMentions", initializer);
        Assert.Contains("IX_DocumentMentions_DocumentCell", initializer);
        Assert.Contains("SyncDocumentMentionsAsync", service);
        Assert.Contains("document_mention", service);
        Assert.Contains("DocumentMentionDraft", service);
        Assert.Contains("DocumentMentionSummary", service);
    }

    [Fact]
    public void DocumentCollaborationAvoidsUnchangedAutosaveAndRemoteRenderLoops()
    {
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("let lastSyncedWorkbookJson", scripts);
        Assert.Contains("let hasUnsavedWorkbookChanges = false", scripts);
        Assert.Contains("let isApplyingRemoteWorkbook = false", scripts);
        Assert.Contains("if (!hasUnsavedWorkbookChanges && contentJson === lastSyncedWorkbookJson) return;", scripts);
        Assert.Contains("markWorkbookChanged", scripts);
        Assert.Contains("markWorkbookSynced", scripts);
        Assert.Contains("runWithoutRemoteSave", scripts);
        Assert.Contains("if (isApplyingRemoteWorkbook) return;", scripts);
        Assert.Contains("if (incomingJson === lastSyncedWorkbookJson)", scripts);
        Assert.Contains("if (hasUnsavedWorkbookChanges || isLuckysheetEditorVisible())", scripts);
        Assert.DoesNotContain("sheetActivate: scheduleSave", scripts);
    }

    [Fact]
    public void DocumentCollaborationSilentlyMergesRemoteCellsAndKeepsDeleteWorking()
    {
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("mergeRemoteWorkbookSilently", scripts);
        Assert.Contains("applySheetCellSilently", scripts);
        Assert.Contains("collectSheetCellMap", scripts);
        Assert.Contains("jfrefreshgrid?.(data, changedRanges)", scripts);
        Assert.Contains("event.key === \"Delete\"", scripts);
        Assert.Contains("setDirectCellValue(cell, \"\")", scripts);
        Assert.DoesNotContain("window.luckysheet.destroy?.();", scripts);
    }

    [Fact]
    public void NotificationsRenderDocumentMentions()
    {
        var notificationsPage = ReadRepoFile("source", "Pages", "Notifications.cshtml");
        var resolver = ReadRepoFile("source", "Services", "NotificationLinkResolver.cs");

        Assert.Contains("document_mention", notificationsPage);
        Assert.Contains("在表格中提到了你", notificationsPage);
        Assert.Contains("item.Kind is \"document_invite\" or \"document_mention\"", resolver);
    }

    [Fact]
    public void SpreadsheetBugFixesStayInPlace()
    {
        var page = ReadRepoFile("source", "Pages", "Document.cshtml");
        var pageModel = ReadRepoFile("source", "Pages", "Document.cshtml.cs");
        var service = ReadRepoFile("source", "Services", "WorkspaceService.cs");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("@if (Model.CanEdit)", page);
        Assert.Contains("return NotFound();", pageModel);
        Assert.Contains("ToUniversalTime()", service);
        Assert.Contains("OBJECT_ID(N'DocumentWorkbookContent', N'U') IS NOT NULL", service);
        Assert.Contains("DELETE FROM DocumentWorkbookContent WHERE DocumentId = @DocumentId;", service);
        Assert.Contains("getLuckysheetfile?.()", scripts);
        Assert.Contains("updated: () =>", scripts);
        Assert.Contains("status: index === activePos ? 1 : 0", scripts);
        Assert.Contains("parseNumericCellText", scripts);
        Assert.Contains("hasMultiCellSelection", scripts);
        Assert.Contains("event.keyCode === 229", scripts);
        Assert.Contains("moveSelectedCell", scripts);
        Assert.Contains("window.luckysheet.exitEditMode?.()", scripts);
        Assert.Contains("document.getElementById(\"luckysheet-rich-text-editor\")", scripts);
        Assert.Contains("isActiveImageVisible", scripts);
        Assert.Contains("luckysheet-imgUpload", scripts);
        Assert.Contains("deleteImage?.({ order: position, idList: [] })", scripts);
        Assert.DoesNotContain("const collected = new Map(mentionState);", scripts);
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        Assert.Contains("body.table-body #luckysheet-modal-dialog-slider-imageCtrl", styles);
        Assert.Contains("body.table-body #luckysheet-modal-dialog-activeImage .luckysheet-modal-dialog-controll", styles);
        Assert.Contains("body.table-body #luckysheet-modal-dialog-cropping .luckysheet-modal-controll-crop", styles);

        var documentsPage = ReadRepoFile("source", "Pages", "Documents.cshtml");
        Assert.Contains("LoadDocumentEditorsAsync", service);
        Assert.Contains("DocumentEditorBadge", service);
        Assert.Contains("data-doc-filter-bar", documentsPage);
        Assert.Contains("data-doc-view-switch", documentsPage);
        Assert.Contains("data-doc-create-modal", documentsPage);
        Assert.Contains("doc-editors-strip", documentsPage);
        Assert.Contains("doc-editors-popover", documentsPage);
        Assert.Contains("data-confirm-title=\"确认删除这个表格？\"", documentsPage);
        Assert.DoesNotContain("onsubmit=\"return confirm", documentsPage);
        Assert.Contains("websystem.docsViewMode", scripts);
        Assert.Contains(".docs-collection[data-view-mode=\"grid\"] .docs-items", styles);
        Assert.Contains(".doc-editors-popover", styles);
        Assert.Contains("body #luckysheet-imageCtrl-colorSelect-dialog", styles);
        Assert.Contains(".sheet-readonly #luckysheet-insertImg-btn-title", styles);

        // Redesigned online spreadsheet editor workspace assertions
        Assert.Contains("GetDocumentEditorsAsync", service);
        Assert.Contains("sheet-header-avatars", page);
        Assert.Contains("data-doc-invite-filter=\"all\"", page);
        Assert.Contains("data-doc-invite-delta", page);
        Assert.Contains("data-sheet-toast", page);
        Assert.Contains("data-sheet-focus-exit", page);
        Assert.Contains("data-sheet-collab-toggle", page);
        Assert.Contains("updateSyncIndicator", scripts);
        Assert.Contains("updateHubIndicator", scripts);
        Assert.Contains(".sheet-focus-bar", styles);
        Assert.Contains(".sheet-toast", styles);
        Assert.Contains(".sheet-view-capsule", styles);
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
