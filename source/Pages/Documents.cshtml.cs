using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 在线表格列表与新建管理页面模型
/// </summary>
public sealed class DocumentsModel(WorkspaceService workspaceService) : PageModel
{
    public IReadOnlyList<DocumentSummary> Documents { get; private set; } = [];
    public IReadOnlyList<string> AvailableCreators { get; private set; } = [];
    public IReadOnlyList<string> AvailableTags { get; private set; } = [];
    public string? FilterMessage { get; private set; }

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Creator { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tag { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? To { get; set; }

    public async Task OnGetAsync()
    {
        var currentUser = User.ToCurrentUser()!;
        var hasFilter = !string.IsNullOrWhiteSpace(Q)
            || !string.IsNullOrWhiteSpace(Creator)
            || !string.IsNullOrWhiteSpace(Tag)
            || From.HasValue
            || To.HasValue;

        if (From.HasValue && To.HasValue && From.Value.Date >= To.Value.Date)
        {
            FilterMessage = "开始日期必须早于结束日期，请调整时间段后重新检索。";
            Documents = [];
            PopulateFilterOptions(await workspaceService.GetDocumentsAsync(currentUser));
            return;
        }

        Documents = await workspaceService.SearchDocumentsAsync(currentUser, Q, Creator, Tag, From, To);
        var allVisible = hasFilter
            ? await workspaceService.GetDocumentsAsync(currentUser)
            : Documents;
        PopulateFilterOptions(allVisible);
    }

    private void PopulateFilterOptions(IReadOnlyList<DocumentSummary> docs)
    {
        var creators = docs
            .Select(doc => doc.Creator?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(Creator)
            && !creators.Contains(Creator.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            creators.Add(Creator.Trim());
        }

        var tags = docs
            .SelectMany(doc => (doc.Tags ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(Tag)
            && !tags.Contains(Tag.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            tags.Add(Tag.Trim());
        }

        AvailableCreators = creators;
        AvailableTags = tags;
    }

    public async Task<IActionResult> OnPostCreateAsync(string title, string tags)
    {
        var id = await workspaceService.CreateDocumentAsync(title, tags ?? "", User.ToCurrentUser()!);
        return RedirectToPage("/Document", new { id });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var deleted = await workspaceService.DeleteDocumentAsync(id, User.ToCurrentUser()!);
        if (!deleted)
        {
            return Forbid();
        }

        return RedirectToPage("/Documents");
    }
}
