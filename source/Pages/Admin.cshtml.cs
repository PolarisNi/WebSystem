using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize(Roles = "Admin")]
/// <summary>
/// 权限管理后台页面模型，处理账号权限、表格授权、公告管理、题目审核与组卷配置
/// </summary>
public sealed class AdminModel(
    AdminService adminService,
    WorkspaceService workspaceService,
    QuizService quizService,
    IWebHostEnvironment environment,
    IOptions<UploadOptions> uploadOptionsAccessor,
    ChunkUploadService chunkUploadService) : PageModel
{
    private readonly UploadOptions uploadOptions = uploadOptionsAccessor.Value;

    private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".tif", ".tiff"
    };

    private static readonly HashSet<string> AllowedFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".xlsm", ".csv",
        ".ppt", ".pptx", ".zip", ".rar", ".7z", ".txt"
    };

    public IReadOnlyList<UserAdminRow> Users { get; private set; } = [];
    public IReadOnlyList<DocumentSummary> Documents { get; private set; } = [];
    public IReadOnlyList<AnnouncementSummary> Announcements { get; private set; } = [];
    public IReadOnlyList<QuizReviewView> Pending { get; private set; } = [];
    public IReadOnlyList<QuizPaperModule> Papers { get; private set; } = [];
    public string Tab { get; private set; } = "account";
    public int? RejectId { get; private set; }
    public int? SelectedUserId { get; private set; }

    [TempData]
    public string? Message { get; set; }

    public async Task OnGetAsync(string? tab, int? reject, string? notice, int? userId = null)
    {
        if (!string.IsNullOrWhiteSpace(notice))
        {
            Message = notice;
        }

        RejectId = reject;
        SelectedUserId = userId;
        Tab = NormalizeTab(tab);
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostCreateUserAsync(
        string? userName,
        string? displayName,
        string? password,
        string? role,
        bool canPost,
        bool isActive)
    {
        var normalizedUserName = (userName ?? "").Trim();
        var normalizedDisplayName = (displayName ?? "").Trim();
        var rawPassword = password ?? "";

        if (string.IsNullOrWhiteSpace(normalizedUserName))
        {
            Message = "创建失败：工号不能为空。";
            return RedirectToAdminTab("account");
        }

        if (normalizedUserName.Length > 64)
        {
            Message = "创建失败：工号长度不能超过 64 位。";
            return RedirectToAdminTab("account");
        }

        if (string.IsNullOrWhiteSpace(normalizedDisplayName))
        {
            Message = "创建失败：姓名不能为空。";
            return RedirectToAdminTab("account");
        }

        if (normalizedDisplayName.Length > 100)
        {
            Message = "创建失败：姓名长度不能超过 100 位。";
            return RedirectToAdminTab("account");
        }

        if (rawPassword.Length < 6)
        {
            Message = "创建失败：初始密码长度不能少于 6 位。";
            return RedirectToAdminTab("account");
        }

        var result = await adminService.CreateUserAsync(
            normalizedUserName,
            normalizedDisplayName,
            rawPassword,
            role ?? "User",
            canPost,
            isActive);

        if (!result.Success)
        {
            Message = result.ErrorMessage ?? "创建失败：请检查输入内容。";
            return RedirectToAdminTab("account");
        }

        Message = $"用户「{normalizedDisplayName}（{normalizedUserName}）」已创建。";
        return RedirectToAdminTab("account", userId: result.UserId);
    }

    public async Task<IActionResult> OnPostUpdateUserAsync(int id, string displayName, string role, bool canPost, bool isActive)
    {
        await adminService.UpdateUserAsync(id, displayName, role, canPost, isActive);
        Message = "用户权限已更新。";
        return RedirectToAdminTab("account", userId: id);
    }

    public async Task<IActionResult> OnPostDocumentPermissionAsync(int documentId, int userId, bool canEdit)
    {
        var state = await adminService.GetDocumentPermissionAsync(documentId, userId);
        if (state is null)
        {
            return NotFound();
        }

        if (state.IsAdmin)
        {
            Message = "管理员默认拥有全部表格编辑权限，无需单独授权。";
            return RedirectToAdminTab("docs");
        }

        await adminService.SetDocumentPermissionAsync(documentId, userId, canEdit);
        Message = "表格编辑权限已更新。";
        return RedirectToAdminTab("docs");
    }

    public async Task<IActionResult> OnGetDocumentPermissionAsync(int documentId, int userId)
    {
        var state = await adminService.GetDocumentPermissionAsync(documentId, userId);
        if (state is null)
        {
            return NotFound();
        }

        return new JsonResult(new
        {
            canEdit = state.CanEdit,
            storedCanEdit = state.StoredCanEdit,
            isAdmin = state.IsAdmin
        });
    }

    public async Task<IActionResult> OnPostCreateAnnouncementAsync(string title, string body)
    {
        if (!ValidateAnnouncementText(title, body))
        {
            Message = "公告保存失败：公告标题和内容不能为空。";
            return RedirectToAdminTab("announcements", "announcement-management");
        }

        var attachments = await ReadAnnouncementAttachmentsAsync();
        if (!ModelState.IsValid)
        {
            Message = GetFirstModelError("公告保存失败，请检查附件和输入内容。");
            return RedirectToAdminTab("announcements", "announcement-management");
        }

        var id = await adminService.CreateAnnouncementAsync(title, body, User.ToCurrentUser()!, attachments);
        Message = "公告已发布。";
        return RedirectToAdminTab("announcements", $"announcement-{id}");
    }

    public async Task<IActionResult> OnPostUpdateAnnouncementAsync(int id, string title, string body)
    {
        if (!ValidateAnnouncementText(title, body))
        {
            Message = "公告保存失败：公告标题和内容不能为空。";
            return RedirectToAdminTab("announcements", $"announcement-{id}");
        }

        var attachments = await ReadAnnouncementAttachmentsAsync();
        if (!ModelState.IsValid)
        {
            Message = GetFirstModelError("公告保存失败，请检查附件和输入内容。");
            return RedirectToAdminTab("announcements", $"announcement-{id}");
        }

        Message = await adminService.UpdateAnnouncementAsync(id, title, body, attachments)
            ? "公告已更新。"
            : "公告不存在或已被删除。";
        return RedirectToAdminTab("announcements", $"announcement-{id}");
    }

    public async Task<IActionResult> OnPostDeleteAnnouncementAsync(int id)
    {
        Message = await adminService.DeleteAnnouncementAsync(id)
            ? "公告已删除。"
            : "公告不存在或已被删除。";
        return RedirectToAdminTab("announcements", "announcement-management");
    }

    public async Task<IActionResult> OnPostDeleteAnnouncementAttachmentAsync(int attachmentId)
    {
        var attachment = await adminService.GetAnnouncementAttachmentAsync(attachmentId);
        if (attachment is null)
        {
            Message = "附件不存在或已被删除。";
            return RedirectToAdminTab("announcements", "announcement-management");
        }

        Message = await adminService.DeleteAnnouncementAttachmentAsync(attachmentId)
            ? "附件已删除。"
            : "附件不存在或已被删除。";
        return RedirectToAdminTab("announcements", $"announcement-{attachment.AnnouncementId}");
    }

    private bool ValidateAnnouncementText(string title, string body)
    {
        if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(body))
        {
            return true;
        }

        ModelState.AddModelError("", "公告标题和内容不能为空。");
        return false;
    }

    private async Task<IReadOnlyList<AnnouncementAttachmentDraft>> ReadAnnouncementAttachmentsAsync()
    {
        var images = Request.Form.Files.GetFiles("images");
        var files = Request.Form.Files.GetFiles("files");
        var uploadedImages = ReadUploadTokens("uploadedImages");
        var uploadedFiles = ReadUploadTokens("uploadedFiles");
        if (images.Count + uploadedImages.Count > uploadOptions.MaxImagesPerPost)
        {
            ModelState.AddModelError("", $"单条公告最多上传 {uploadOptions.MaxImagesPerPost} 张图片。");
            return [];
        }

        if (files.Count + uploadedFiles.Count > uploadOptions.MaxFilesPerPost)
        {
            ModelState.AddModelError("", $"单条公告最多上传 {uploadOptions.MaxFilesPerPost} 个文件。");
            return [];
        }

        var attachments = (await SaveAnnouncementAttachmentsAsync(images, files)).ToList();
        if (!ModelState.IsValid)
        {
            return attachments;
        }

        try
        {
            attachments.AddRange(await chunkUploadService.ConsumeAnnouncementAttachmentsAsync(uploadedImages, uploadedFiles, User.ToCurrentUser()!, HttpContext.RequestAborted));
        }
        catch (UploadValidationException ex)
        {
            ModelState.AddModelError("", ex.Message);
        }

        return attachments;
    }

    private async Task<IReadOnlyList<AnnouncementAttachmentDraft>> SaveAnnouncementAttachmentsAsync(IReadOnlyList<IFormFile> images, IReadOnlyList<IFormFile> files)
    {
        var attachments = new List<AnnouncementAttachmentDraft>();
        if (images.Count == 0 && files.Count == 0)
        {
            return attachments;
        }

        var dateFolder = DateTime.UtcNow.ToString("yyyyMMdd");
        var uploadRoot = Path.Combine(environment.WebRootPath, "uploads", "announcements", dateFolder);
        Directory.CreateDirectory(uploadRoot);

        foreach (var image in images.Where(x => x.Length > 0))
        {
            await SaveAnnouncementAttachmentAsync(image, AllowedImageExtensions, "image", "仅支持 JPG、PNG、GIF、WEBP、BMP、TIFF 图片。", attachments, dateFolder, uploadRoot);
            if (!ModelState.IsValid)
            {
                return attachments;
            }
        }

        foreach (var file in files.Where(x => x.Length > 0))
        {
            await SaveAnnouncementAttachmentAsync(file, AllowedFileExtensions, "file", "仅支持 PDF、Office、压缩包和文本文件。", attachments, dateFolder, uploadRoot);
            if (!ModelState.IsValid)
            {
                return attachments;
            }
        }

        return attachments;
    }

    private async Task SaveAnnouncementAttachmentAsync(
        IFormFile file,
        HashSet<string> allowedExtensions,
        string displayKind,
        string invalidMessage,
        List<AnnouncementAttachmentDraft> attachments,
        string dateFolder,
        string uploadRoot)
    {
        var originalName = Path.GetFileName(file.FileName);
        var ext = Path.GetExtension(originalName).ToLowerInvariant();
        if (!allowedExtensions.Contains(ext))
        {
            ModelState.AddModelError("", invalidMessage);
            return;
        }

        var maxBytes = displayKind == "image" ? uploadOptions.MaxImageBytes : uploadOptions.MaxFileBytes;
        if (file.Length > maxBytes)
        {
            ModelState.AddModelError("", displayKind == "image"
                ? $"单张图片不能超过 {FormatSize(maxBytes)}。"
                : $"单个文件不能超过 {FormatSize(maxBytes)}。");
            return;
        }

        var storedName = $"{Guid.NewGuid():N}{ext}";
        var filePath = Path.Combine(uploadRoot, storedName);
        await using var stream = System.IO.File.Create(filePath);
        await file.CopyToAsync(stream);

        attachments.Add(new AnnouncementAttachmentDraft(
            originalName,
            $"/uploads/announcements/{dateFolder}/{storedName}",
            string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
            file.Length,
            displayKind));
    }

    private IReadOnlyList<string> ReadUploadTokens(string key)
        => Request.Form[key]
            .Select(value => value?.Trim() ?? "")
            .Where(value => value.Length > 0)
            .ToList();

    public async Task<IActionResult> OnPostApproveAsync(int submissionId)
    {
        try
        {
            await quizService.ApproveAsync(User.ToCurrentUser()!, submissionId);
            Message = "已通过，题目进入题库并默认上架。";
        }
        catch (QuizException ex)
        {
            Message = ex.Message;
        }

        return RedirectToAdminTab("review");
    }

    public async Task<IActionResult> OnPostRejectAsync(int submissionId, string? reason)
    {
        try
        {
            await quizService.RejectAsync(User.ToCurrentUser()!, submissionId, reason);
            Message = "已驳回。";
            return RedirectToAdminTab("review");
        }
        catch (QuizException ex)
        {
            Message = ex.Message;
            return RedirectToAdminTab("review", reject: submissionId);
        }
    }

    public async Task<IActionResult> OnPostSavePaperAsync()
    {
        var inputs = QuizRules.ExamModules.Select(module =>
        {
            var isMixed = QuizRules.IsMixed(module.Code);
            var mode = Request.Form["mode-" + module.Code].ToString() == "sample" ? "sample" : "all";
            var defaultCount = isMixed ? 50 : 10;
            var defaultMinutes = isMixed ? 60 : 30;
            var count = int.TryParse(Request.Form["count-" + module.Code], out var parsedCount) ? parsedCount : defaultCount;
            var minutes = int.TryParse(Request.Form["minutes-" + module.Code], out var parsedMinutes) ? parsedMinutes : defaultMinutes;
            var open = Request.Form["open-" + module.Code] == "true";
            return new QuizPaperInput(module.Code, mode, count, minutes, open);
        }).ToList();

        try
        {
            await quizService.SavePaperAsync(User.ToCurrentUser()!, inputs);
            Message = "答题管理设置已保存。";
        }
        catch (QuizException ex)
        {
            Message = ex.Message;
        }

        return RedirectToAdminTab("quiz");
    }

    private async Task LoadAsync()
    {
        var user = User.ToCurrentUser()!;
        Users = await adminService.GetUsersAsync();
        Documents = await workspaceService.GetDocumentsAsync(user);
        Announcements = await adminService.GetAnnouncementsAsync();
        Pending = await quizService.GetPendingReviewsAsync();
        Papers = await quizService.GetPapersAsync();
    }

    private static string NormalizeTab(string? tab)
        => tab is "docs" or "announcements" or "review" or "quiz" or "account"
            ? tab
            : tab == "paper" ? "quiz" : "account";

    private IActionResult RedirectToAdminTab(string tab, string? fragment = null, int? reject = null, int? userId = null)
        => RedirectToPage("/Admin", null, new { tab, reject, userId }, fragment);

    private string GetFirstModelError(string fallback)
        => ModelState.Values
            .SelectMany(x => x.Errors)
            .Select(x => x.ErrorMessage)
            .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? fallback;

    private static string FormatSize(long bytes)
        => bytes >= 1024 * 1024 * 1024
            ? $"{bytes / 1024d / 1024d / 1024d:0.#}GB"
            : $"{bytes / 1024d / 1024d:0.#}MB";
}
