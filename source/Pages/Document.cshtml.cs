using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 在线表格协同编辑详情页面模型
/// </summary>
public sealed class DocumentModel(WorkspaceService workspaceService) : PageModel
{
    public int DocumentId { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanInvite { get; private set; }
    public string DocumentTitle { get; private set; } = "在线表格";
    public IReadOnlyList<DocumentCollaborator> Collaborators { get; private set; } = [];
    public IReadOnlyList<DocumentEditorBadge> Editors { get; private set; } = [];

    [TempData]
    public string? InviteMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var title = await workspaceService.GetDocumentTitleAsync(id);
        if (title is null)
        {
            return NotFound();
        }

        var user = User.ToCurrentUser()!;
        DocumentId = id;
        DocumentTitle = title;
        CanEdit = await workspaceService.CanEditDocumentAsync(id, user);
        CanInvite = await workspaceService.CanManageDocumentInvitesAsync(id, user);
        Editors = await workspaceService.GetDocumentEditorsAsync(id);
        if (CanInvite)
        {
            Collaborators = await workspaceService.GetDocumentCollaboratorsAsync(id, user);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostRenameAsync(int id, string title)
    {
        var user = User.ToCurrentUser();
        if (user is null)
        {
            return Challenge();
        }

        if (!await workspaceService.CanEditDocumentAsync(id, user))
        {
            return Forbid();
        }

        var nextTitle = title.Trim();
        if (!string.IsNullOrWhiteSpace(nextTitle) && nextTitle.Length <= 160)
        {
            await workspaceService.RenameDocumentAsync(id, nextTitle);
        }

        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostInviteAsync(int id)
    {
        var user = User.ToCurrentUser();
        if (user is null)
        {
            return Challenge();
        }

        if (!await workspaceService.CanManageDocumentInvitesAsync(id, user))
        {
            return Forbid();
        }

        var managedUserIds = ReadUserIds("managedUserIds");
        var editorUserIds = ReadUserIds("editorUserIds");
        var (invited, revoked) = await workspaceService.SyncDocumentEditorsAsync(id, managedUserIds, editorUserIds, user);
        InviteMessage = invited < 0
            ? "当前账号没有调整该表格协作者的权限。"
            : invited == 0 && revoked == 0
                ? "协作者没有变化。"
                : $"已更新协作者：邀请 {invited} 人，撤销 {revoked} 人。";

        return RedirectToPage(new { id });
    }

    private List<int> ReadUserIds(string key)
        => Request.Form[key]
            .Select(value => int.TryParse(value, out var userId) ? userId : 0)
            .Where(userId => userId > 0)
            .Distinct()
            .ToList();
}
