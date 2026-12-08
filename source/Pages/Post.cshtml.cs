using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 论坛帖子详情、评论回复与点赞页面模型
/// </summary>
public sealed class PostModel(
    WorkspaceService workspaceService,
    IWebHostEnvironment environment,
    IOptions<UploadOptions> uploadOptionsAccessor,
    ChunkUploadService chunkUploadService) : PageModel
{
    private readonly UploadOptions uploadOptions = uploadOptionsAccessor.Value;

    private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".tif", ".tiff"
    };

    private static readonly HashSet<string> AllowedFileExtensions = CreateFileExtensions();

    private static HashSet<string> CreateFileExtensions()
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".xlsm", ".csv",
            ".ppt", ".pptx", ".zip", ".rar", ".7z", ".txt"
        };
        extensions.UnionWith(SourceFilePolicy.Extensions);
        return extensions;
    }

    public PostSummary? Post { get; private set; }
    public IReadOnlyList<CommentSummary> Comments { get; private set; } = [];
    public IReadOnlyList<MentionUser> MentionableUsers { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var result = await workspaceService.GetPostAsync(id, User.ToCurrentUser()!);
        if (result is null)
        {
            return NotFound();
        }

        (Post, Comments) = result.Value;
        MentionableUsers = await workspaceService.GetMentionableUsersAsync(User.ToCurrentUser()!);
        return Page();
    }

    public async Task<IActionResult> OnPostVoteAsync(int id, int optionId)
    {
        await workspaceService.VotePollAsync(id, optionId, User.ToCurrentUser()!);
        return RedirectToPage("/Post", new { id });
    }

    public async Task<IActionResult> OnPostLikeAsync(int id)
    {
        await workspaceService.TogglePostLikeAsync(id, User.ToCurrentUser()!);
        return RedirectToPage("/Post", new { id });
    }

    public async Task<IActionResult> OnPostLikeCommentAsync(int id, int commentId)
    {
        await workspaceService.ToggleCommentLikeAsync(commentId, User.ToCurrentUser()!);
        return Redirect($"/Post/{id}#comment-{commentId}");
    }

    public async Task<IActionResult> OnPostCommentAsync(int id, string? body, int? parentCommentId)
    {
        body = ForumContentFormatter.AppendCodeBlocks(
            body,
            Request.Form["codeBlockLanguage"],
            Request.Form["codeBlockContent"]);
        var user = User.ToCurrentUser()!;
        if (!user.CanPost)
        {
            return Forbid();
        }

        var images = Request.Form.Files.GetFiles("images");
        var files = Request.Form.Files.GetFiles("files");
        var uploadedImages = ReadUploadTokens("uploadedImages");
        var uploadedFiles = ReadUploadTokens("uploadedFiles");
        var sourceUploads = SourceFilePolicy.ReadUploads(Request.Form["uploadedSources"]);
        if (images.Count + uploadedImages.Count > uploadOptions.MaxImagesPerPost)
        {
            ModelState.AddModelError("", $"单条回复最多上传 {uploadOptions.MaxImagesPerPost} 张图片。");
            return await ReloadPostAsync(id);
        }

        if (files.Count + uploadedFiles.Count + sourceUploads.Ids.Count > uploadOptions.MaxFilesPerPost)
        {
            ModelState.AddModelError("", $"单条回复最多上传 {uploadOptions.MaxFilesPerPost} 个文件。");
            return await ReloadPostAsync(id);
        }

        var attachments = (await SaveCommentAttachmentsAsync(images, files)).ToList();
        if (!ModelState.IsValid)
        {
            return await ReloadPostAsync(id);
        }

        try
        {
            attachments.AddRange(await chunkUploadService.ConsumeCommentAttachmentsAsync(
                uploadedImages,
                uploadedFiles,
                user,
                HttpContext.RequestAborted,
                sourceUploads.Ids,
                sourceUploads.Languages));
        }
        catch (UploadValidationException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return await ReloadPostAsync(id);
        }

        if (string.IsNullOrWhiteSpace(body) && attachments.Count == 0)
        {
            ModelState.AddModelError("", "回复内容、图片或文件至少填写一项。");
            return await ReloadPostAsync(id);
        }

        await workspaceService.AddCommentAsync(id, body, user, parentCommentId, attachments, ReadMentionedUserIds());
        return RedirectToPage("/Post", new { id });
    }

    public async Task<IActionResult> OnPostDeleteCommentAsync(int id, int commentId)
    {
        var deleted = await workspaceService.DeleteCommentAsync(commentId, User.ToCurrentUser()!);
        if (!deleted)
        {
            return Forbid();
        }

        return RedirectToPage("/Post", new { id });
    }

    public async Task<IActionResult> OnPostDeletePostAsync(int id)
    {
        var deleted = await workspaceService.DeletePostAsync(id, User.ToCurrentUser()!);
        if (!deleted)
        {
            return Forbid();
        }

        return RedirectToPage("/Posts");
    }

    private async Task<IActionResult> ReloadPostAsync(int id)
    {
        await OnGetAsync(id);
        return Page();
    }

    private async Task<IReadOnlyList<CommentAttachmentDraft>> SaveCommentAttachmentsAsync(IReadOnlyList<IFormFile> images, IReadOnlyList<IFormFile> files)
    {
        var attachments = new List<CommentAttachmentDraft>();
        if (images.Count == 0 && files.Count == 0)
        {
            return attachments;
        }

        var dateFolder = DateTime.UtcNow.ToString("yyyyMMdd");
        var uploadRoot = Path.Combine(environment.WebRootPath, "uploads", "comments", dateFolder);
        Directory.CreateDirectory(uploadRoot);

        foreach (var image in images.Where(x => x.Length > 0))
        {
            await SaveCommentAttachmentAsync(image, AllowedImageExtensions, "image", "仅支持 JPG、PNG、GIF、WEBP、BMP、TIFF 图片。", attachments, dateFolder, uploadRoot);
            if (!ModelState.IsValid)
            {
                return attachments;
            }
        }

        foreach (var file in files.Where(x => x.Length > 0))
        {
            await SaveCommentAttachmentAsync(file, AllowedFileExtensions, "file", "仅支持 PDF、Office、压缩包和文本文件。", attachments, dateFolder, uploadRoot);
            if (!ModelState.IsValid)
            {
                return attachments;
            }
        }

        return attachments;
    }

    private async Task SaveCommentAttachmentAsync(
        IFormFile file,
        HashSet<string> allowedExtensions,
        string displayKind,
        string invalidMessage,
        List<CommentAttachmentDraft> attachments,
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
        await using (var stream = System.IO.File.Create(filePath))
        {
            await file.CopyToAsync(stream);
        }

        var (kind, language) = SourceFilePolicy.ClassifyAttachment(displayKind, filePath, originalName, null);
        attachments.Add(new CommentAttachmentDraft(
            originalName,
            $"/uploads/comments/{dateFolder}/{storedName}",
            string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
            file.Length,
            kind,
            language));
    }

    private IReadOnlyList<string> ReadUploadTokens(string key)
        => Request.Form[key]
            .Select(value => value?.Trim() ?? "")
            .Where(value => value.Length > 0)
            .ToList();

    private IReadOnlyList<int> ReadMentionedUserIds()
        => Request.Form["mentionedUserIds"]
            .Select(value => int.TryParse(value, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct()
            .Take(50)
            .ToList();

    private static string FormatSize(long bytes)
        => bytes >= 1024 * 1024 * 1024
            ? $"{bytes / 1024d / 1024d / 1024d:0.#}GB"
            : $"{bytes / 1024d / 1024d:0.#}MB";
}
