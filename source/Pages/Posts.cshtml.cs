using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 论坛动态首页、发帖与搜索页面模型
/// </summary>
public sealed class PostsModel(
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

    public IReadOnlyList<PostSummary> Posts { get; private set; } = [];
    public IReadOnlyList<MentionUser> MentionableUsers { get; private set; } = [];

    [TempData]
    public string? ToastMessage { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    public async Task OnGetAsync()
    {
        var user = User.ToCurrentUser()!;
        Posts = await workspaceService.SearchPostsAsync(Q, user);
        MentionableUsers = await workspaceService.GetMentionableUsersAsync(user);
    }

    public async Task<IActionResult> OnPostCreatePostAsync(string title, string? body)
    {
        var user = User.ToCurrentUser()!;
        if (!user.CanPost)
        {
            return Forbid();
        }

        title = title.Trim();
        body = ForumContentFormatter.AppendCodeBlocks(
            body,
            Request.Form["codeBlockLanguage"],
            Request.Form["codeBlockContent"]);
        var images = Request.Form.Files.GetFiles("images");
        var files = Request.Form.Files.GetFiles("files");
        var uploadedImages = ReadUploadTokens("uploadedImages");
        var uploadedFiles = ReadUploadTokens("uploadedFiles");
        var sourceUploads = SourceFilePolicy.ReadUploads(Request.Form["uploadedSources"]);
        if (string.IsNullOrWhiteSpace(title))
        {
            ModelState.AddModelError("", "标题不能为空。");
            await OnGetAsync();
            return Page();
        }

        if (string.IsNullOrWhiteSpace(body) &&
            images.Count + uploadedImages.Count + files.Count + uploadedFiles.Count + sourceUploads.Ids.Count == 0)
        {
            ModelState.AddModelError("", "正文、图片或文件至少填写一项。");
            await OnGetAsync();
            return Page();
        }

        if (images.Count + uploadedImages.Count > uploadOptions.MaxImagesPerPost)
        {
            ModelState.AddModelError("", $"单条动态最多上传 {uploadOptions.MaxImagesPerPost} 张图片。");
            await OnGetAsync();
            return Page();
        }

        if (files.Count + uploadedFiles.Count + sourceUploads.Ids.Count > uploadOptions.MaxFilesPerPost)
        {
            ModelState.AddModelError("", $"单条动态最多上传 {uploadOptions.MaxFilesPerPost} 个文件。");
            await OnGetAsync();
            return Page();
        }

        var attachments = (await SaveAttachmentsAsync(images, files)).ToList();
        if (!ModelState.IsValid)
        {
            await OnGetAsync();
            return Page();
        }

        var poll = BuildPollDraft();
        if (Request.Form["pollEnabled"] == "true" && poll is null)
        {
            ModelState.AddModelError("", "投票至少需要 2 个有效选项，每个选项最多 25 个字符。");
            await OnGetAsync();
            return Page();
        }

        try
        {
            attachments.AddRange(await chunkUploadService.ConsumePostAttachmentsAsync(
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
            await OnGetAsync();
            return Page();
        }

        var mentionedUserIds = ReadMentionedUserIds();
        await workspaceService.CreatePostAsync(title, body, attachments, poll, user, mentionedUserIds);
        ToastMessage = "发布成功";
        return RedirectToPage("/Posts", new { Q });
    }

    public async Task<IActionResult> OnPostVoteAsync(int id, int optionId)
    {
        await workspaceService.VotePollAsync(id, optionId, User.ToCurrentUser()!);
        return RedirectToPage("/Posts", new { Q });
    }

    public async Task<IActionResult> OnPostLikeAsync(int id)
    {
        await workspaceService.TogglePostLikeAsync(id, User.ToCurrentUser()!);
        return RedirectToPage("/Posts", new { Q });
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var deleted = await workspaceService.DeletePostAsync(id, User.ToCurrentUser()!);
        if (!deleted)
        {
            return Forbid();
        }

        return RedirectToPage("/Posts", new { Q });
    }

    private async Task<IReadOnlyList<PostAttachmentDraft>> SaveAttachmentsAsync(IReadOnlyList<IFormFile> images, IReadOnlyList<IFormFile> files)
    {
        var attachments = new List<PostAttachmentDraft>();
        if (images.Count == 0 && files.Count == 0)
        {
            return attachments;
        }

        var dateFolder = DateTime.UtcNow.ToString("yyyyMMdd");
        var uploadRoot = Path.Combine(environment.WebRootPath, "uploads", "posts", dateFolder);
        Directory.CreateDirectory(uploadRoot);

        foreach (var image in images.Where(x => x.Length > 0))
        {
            await SaveAttachmentAsync(image, AllowedImageExtensions, "image", "仅支持 JPG、PNG、GIF、WEBP、BMP、TIFF 图片。", attachments, dateFolder, uploadRoot);
            if (!ModelState.IsValid)
            {
                return attachments;
            }
        }

        foreach (var file in files.Where(x => x.Length > 0))
        {
            await SaveAttachmentAsync(file, AllowedFileExtensions, "file", "仅支持 PDF、Office、压缩包和文本文件。", attachments, dateFolder, uploadRoot);
            if (!ModelState.IsValid)
            {
                return attachments;
            }
        }

        return attachments;
    }

    private async Task SaveAttachmentAsync(
        IFormFile file,
        HashSet<string> allowedExtensions,
        string displayKind,
        string invalidMessage,
        List<PostAttachmentDraft> attachments,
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
        attachments.Add(new PostAttachmentDraft(
            originalName,
            $"/uploads/posts/{dateFolder}/{storedName}",
            string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
            file.Length,
            kind,
            language));
    }

    private PostPollDraft? BuildPollDraft()
    {
        if (Request.Form["pollEnabled"] != "true")
        {
            return null;
        }

        var options = Request.Form["pollOptions"]
            .Select(x => x?.Trim() ?? "")
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Take(10)
            .ToList();

        if (options.Count < 2 || options.Any(x => x.Length > 25))
        {
            return null;
        }

        var days = ReadInt("pollDays", 1, 0, 7);
        var hours = ReadInt("pollHours", 0, 0, 23);
        var minutes = ReadInt("pollMinutes", 0, 0, 59);
        var duration = TimeSpan.FromDays(days) + TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes);
        if (duration <= TimeSpan.Zero)
        {
            duration = TimeSpan.FromDays(1);
        }

        return new PostPollDraft(options, DateTime.UtcNow.Add(duration));
    }

    private int ReadInt(string key, int fallback, int min, int max)
    {
        return int.TryParse(Request.Form[key], out var value) ? Math.Clamp(value, min, max) : fallback;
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
