using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace WebSystem.Services;

public sealed record UploadSessionRequest(string? FileName, string? ContentType, long FileSize, string? DisplayKind);

public sealed record UploadSessionResponse(string UploadId, long ChunkSizeBytes, int TotalChunks, long FileSize, string FileName, string DisplayKind);

public sealed class UploadValidationException(string message) : Exception(message);

/// <summary>
/// 大文件分片上传服务，负责上传会话管理、分片落盘合并及消费后清理
/// </summary>
public sealed class ChunkUploadService(
    IWebHostEnvironment environment,
    IOptions<UploadOptions> uploadOptionsAccessor,
    ILogger<ChunkUploadService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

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

    private static readonly HashSet<string> AllowedSourceExtensions = new(SourceFilePolicy.Extensions, StringComparer.OrdinalIgnoreCase);

    private readonly UploadOptions uploadOptions = uploadOptionsAccessor.Value;

    public async Task<UploadSessionResponse> StartAsync(UploadSessionRequest request, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var fileName = Path.GetFileName(request.FileName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new UploadValidationException("请选择需要上传的文件。");
        }

        var displayKind = NormalizeDisplayKind(request.DisplayKind);
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var allowedExtensions = displayKind switch
        {
            "image" => AllowedImageExtensions,
            "source" => AllowedSourceExtensions,
            _ => AllowedFileExtensions
        };
        if (!allowedExtensions.Contains(extension))
        {
            throw new UploadValidationException(displayKind switch
            {
                "image" => "仅支持 JPG、PNG、GIF、WEBP、BMP、TIFF 图片。",
                "source" => "仅支持常见源代码扩展名。",
                _ => "仅支持 PDF、Office、压缩包、文本和常见源代码文件。"
            });
        }

        var maxBytes = displayKind == "image" ? uploadOptions.MaxImageBytes : uploadOptions.MaxFileBytes;
        if (request.FileSize <= 0)
        {
            throw new UploadValidationException("文件大小无效，请重新选择文件。");
        }

        if (request.FileSize > maxBytes)
        {
            throw new UploadValidationException(displayKind == "image"
                ? $"单张图片不能超过 {FormatSize(maxBytes)}。"
                : $"单个文件不能超过 {FormatSize(maxBytes)}。");
        }

        var chunkSize = Math.Max(1, Math.Min(uploadOptions.ChunkSizeBytes, uploadOptions.MaxRequestBodyBytes));
        var totalChunksLong = (request.FileSize + chunkSize - 1) / chunkSize;
        if (totalChunksLong > int.MaxValue)
        {
            throw new UploadValidationException("文件过大，无法创建上传任务。");
        }

        var uploadId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var sessionDir = GetSessionDirectory(uploadId, user);
        Directory.CreateDirectory(sessionDir);

        var manifest = new UploadManifest
        {
            UploadId = uploadId,
            UserId = user.Id,
            FileName = fileName,
            StoredName = $"{Guid.NewGuid():N}{extension}",
            ContentType = string.IsNullOrWhiteSpace(request.ContentType) ? "application/octet-stream" : request.ContentType.Trim(),
            DisplayKind = displayKind,
            FileSize = request.FileSize,
            ChunkSizeBytes = chunkSize,
            TotalChunks = (int)totalChunksLong,
            CreatedAt = DateTimeOffset.UtcNow
        };

        await SaveManifestAsync(manifest, cancellationToken);
        return ToResponse(manifest);
    }

    public async Task SaveChunkAsync(string uploadId, int chunkIndex, Stream body, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var manifest = await LoadManifestAsync(uploadId, user, cancellationToken);
        if (manifest.Completed)
        {
            return;
        }

        if (chunkIndex < 0 || chunkIndex >= manifest.TotalChunks)
        {
            throw new UploadValidationException("分片序号无效，请重新上传。");
        }

        var expectedLength = GetExpectedChunkLength(manifest, chunkIndex);
        var sessionDir = GetSessionDirectory(manifest.UploadId, user);
        var uploadPath = GetUploadingPath(manifest, user);
        var markerPath = GetChunkMarkerPath(sessionDir, chunkIndex);
        var tempMarkerPath = $"{markerPath}.tmp";

        try
        {
            await using (var output = new FileStream(uploadPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1024 * 1024, FileOptions.Asynchronous | FileOptions.RandomAccess))
            {
                output.Seek((long)chunkIndex * manifest.ChunkSizeBytes, SeekOrigin.Begin);
                var written = await CopyLimitedAsync(body, output, expectedLength + 1, cancellationToken);
                if (written != expectedLength)
                {
                    throw new UploadValidationException("分片大小不匹配，请重新选择文件后上传。");
                }

                if (chunkIndex == manifest.TotalChunks - 1)
                {
                    output.SetLength(manifest.FileSize);
                }
            }

            await File.WriteAllTextAsync(tempMarkerPath, expectedLength.ToString(CultureInfo.InvariantCulture), cancellationToken);
            File.Move(tempMarkerPath, markerPath, true);
        }
        catch
        {
            TryDeleteFile(tempMarkerPath);
            throw;
        }
    }

    public async Task<UploadSessionResponse> CompleteAsync(string uploadId, CurrentUser user, CancellationToken cancellationToken = default)
    {
        var manifest = await LoadManifestAsync(uploadId, user, cancellationToken);
        if (manifest.Completed)
        {
            return ToResponse(manifest);
        }

        var sessionDir = GetSessionDirectory(manifest.UploadId, user);
        for (var index = 0; index < manifest.TotalChunks; index++)
        {
            var markerPath = GetChunkMarkerPath(sessionDir, index);
            if (!File.Exists(markerPath)
                || !long.TryParse(await File.ReadAllTextAsync(markerPath, cancellationToken), NumberStyles.Integer, CultureInfo.InvariantCulture, out var markerLength)
                || markerLength != GetExpectedChunkLength(manifest, index))
            {
                throw new UploadValidationException("文件分片未上传完整，请重试。");
            }
        }

        var uploadingPath = GetUploadingPath(manifest, user);
        if (!File.Exists(uploadingPath) || new FileInfo(uploadingPath).Length != manifest.FileSize)
        {
            throw new UploadValidationException("文件上传校验失败，请重新上传。");
        }

        var completedPath = GetCompletedPath(manifest, user);
        File.Move(uploadingPath, completedPath, true);
        for (var index = 0; index < manifest.TotalChunks; index++)
        {
            TryDeleteFile(GetChunkMarkerPath(sessionDir, index));
        }

        manifest.Completed = true;
        await SaveManifestAsync(manifest, cancellationToken);
        return ToResponse(manifest);
    }

    public async Task<IReadOnlyList<PostAttachmentDraft>> ConsumePostAttachmentsAsync(
        IEnumerable<string?> imageUploadIds,
        IEnumerable<string?> fileUploadIds,
        CurrentUser user,
        CancellationToken cancellationToken = default,
        IEnumerable<string?>? sourceUploadIds = null,
        IReadOnlyDictionary<string, string>? sourceLanguages = null)
    {
        var attachments = new List<PostAttachmentDraft>();
        foreach (var uploadId in ReadTokens(imageUploadIds))
        {
            var consumed = await ConsumeAsync(uploadId, "image", "posts", user, cancellationToken);
            attachments.Add(new PostAttachmentDraft(consumed.FileName, consumed.StoredPath, consumed.ContentType, consumed.FileSize, consumed.DisplayKind));
        }

        foreach (var uploadId in ReadTokens(fileUploadIds))
        {
            var consumed = await ConsumeAsync(uploadId, "file", "posts", user, cancellationToken);
            attachments.Add(ToPostDraft(consumed, null));
        }

        foreach (var uploadId in ReadTokens(sourceUploadIds ?? []))
        {
            var consumed = await ConsumeAsync(uploadId, "source", "posts", user, cancellationToken);
            sourceLanguages ??= new Dictionary<string, string>();
            sourceLanguages.TryGetValue(uploadId, out var language);
            attachments.Add(ToPostDraft(consumed, language));
        }

        return attachments;
    }

    public async Task<IReadOnlyList<CommentAttachmentDraft>> ConsumeCommentAttachmentsAsync(
        IEnumerable<string?> imageUploadIds,
        IEnumerable<string?> fileUploadIds,
        CurrentUser user,
        CancellationToken cancellationToken = default,
        IEnumerable<string?>? sourceUploadIds = null,
        IReadOnlyDictionary<string, string>? sourceLanguages = null)
    {
        var attachments = new List<CommentAttachmentDraft>();
        foreach (var uploadId in ReadTokens(imageUploadIds))
        {
            var consumed = await ConsumeAsync(uploadId, "image", "comments", user, cancellationToken);
            attachments.Add(new CommentAttachmentDraft(consumed.FileName, consumed.StoredPath, consumed.ContentType, consumed.FileSize, consumed.DisplayKind));
        }

        foreach (var uploadId in ReadTokens(fileUploadIds))
        {
            var consumed = await ConsumeAsync(uploadId, "file", "comments", user, cancellationToken);
            attachments.Add(ToCommentDraft(consumed, null));
        }

        foreach (var uploadId in ReadTokens(sourceUploadIds ?? []))
        {
            var consumed = await ConsumeAsync(uploadId, "source", "comments", user, cancellationToken);
            sourceLanguages ??= new Dictionary<string, string>();
            sourceLanguages.TryGetValue(uploadId, out var language);
            attachments.Add(ToCommentDraft(consumed, language));
        }

        return attachments;
    }

    public async Task<IReadOnlyList<AnnouncementAttachmentDraft>> ConsumeAnnouncementAttachmentsAsync(
        IEnumerable<string?> imageUploadIds,
        IEnumerable<string?> fileUploadIds,
        CurrentUser user,
        CancellationToken cancellationToken = default)
    {
        var attachments = new List<AnnouncementAttachmentDraft>();
        foreach (var uploadId in ReadTokens(imageUploadIds))
        {
            var consumed = await ConsumeAsync(uploadId, "image", "announcements", user, cancellationToken);
            attachments.Add(new AnnouncementAttachmentDraft(consumed.FileName, consumed.StoredPath, consumed.ContentType, consumed.FileSize, consumed.DisplayKind));
        }

        foreach (var uploadId in ReadTokens(fileUploadIds))
        {
            var consumed = await ConsumeAsync(uploadId, "file", "announcements", user, cancellationToken);
            attachments.Add(new AnnouncementAttachmentDraft(consumed.FileName, consumed.StoredPath, consumed.ContentType, consumed.FileSize, consumed.DisplayKind));
        }

        return attachments;
    }

    /// <summary>
    /// 消费已完成分片上传的聊天图片或文件，并归档至 wwwroot/uploads/chat 目录
    /// </summary>
    public async Task<ChatAttachmentDraft> ConsumeChatAttachmentAsync(
        string uploadId,
        string expectedDisplayKind,
        CurrentUser user,
        CancellationToken cancellationToken = default)
    {
        var kind = string.Equals(expectedDisplayKind, "image", StringComparison.OrdinalIgnoreCase) ? "image" : "file";
        var consumed = await ConsumeAsync(uploadId, kind, "chat", user, cancellationToken);
        return new ChatAttachmentDraft(
            consumed.FileName,
            consumed.StoredPath,
            consumed.ContentType,
            consumed.FileSize,
            kind);
    }

    /// <summary>
    /// 批量消费聊天待发送托盘中的多张图片与多个文件附件
    /// </summary>
    public async Task<IReadOnlyList<ChatAttachmentDraft>> ConsumeChatAttachmentsAsync(
        IEnumerable<string?>? imageUploadIds,
        IEnumerable<string?>? fileUploadIds,
        CurrentUser user,
        CancellationToken cancellationToken = default)
    {
        var imageIds = ReadTokens(imageUploadIds ?? []);
        var fileIds = ReadTokens(fileUploadIds ?? []);

        if (imageIds.Count > ChatRules.MaxImagesPerMessage)
        {
            throw new UploadValidationException($"单条消息最多发送 {ChatRules.MaxImagesPerMessage} 张图片。");
        }

        if (fileIds.Count > ChatRules.MaxFilesPerMessage)
        {
            throw new UploadValidationException($"单条消息最多发送 {ChatRules.MaxFilesPerMessage} 个文件。");
        }

        var drafts = new List<ChatAttachmentDraft>(imageIds.Count + fileIds.Count);
        foreach (var uploadId in imageIds)
        {
            drafts.Add(await ConsumeChatAttachmentAsync(uploadId, "image", user, cancellationToken));
        }

        foreach (var uploadId in fileIds)
        {
            drafts.Add(await ConsumeChatAttachmentAsync(uploadId, "file", user, cancellationToken));
        }

        return drafts;
    }

    private PostAttachmentDraft ToPostDraft(ConsumedUpload consumed, string? requestedLanguage)
    {
        var (kind, language) = ClassifyConsumed(consumed, requestedLanguage);
        return new PostAttachmentDraft(consumed.FileName, consumed.StoredPath, consumed.ContentType, consumed.FileSize, kind, language);
    }

    private CommentAttachmentDraft ToCommentDraft(ConsumedUpload consumed, string? requestedLanguage)
    {
        var (kind, language) = ClassifyConsumed(consumed, requestedLanguage);
        return new CommentAttachmentDraft(consumed.FileName, consumed.StoredPath, consumed.ContentType, consumed.FileSize, kind, language);
    }

    private (string DisplayKind, string? InlineLanguage) ClassifyConsumed(ConsumedUpload consumed, string? requestedLanguage)
    {
        var relative = consumed.StoredPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
        var absolute = Path.GetFullPath(Path.Combine(environment.WebRootPath, relative));
        return SourceFilePolicy.ClassifyAttachment(consumed.DisplayKind, absolute, consumed.FileName, requestedLanguage);
    }

    private async Task<ConsumedUpload> ConsumeAsync(string uploadId, string expectedDisplayKind, string area, CurrentUser user, CancellationToken cancellationToken)
    {
        var manifest = await LoadManifestAsync(uploadId, user, cancellationToken);
        if (manifest.Consumed)
        {
            throw new UploadValidationException("文件已经提交过，请重新选择文件。");
        }

        if (!manifest.Completed)
        {
            throw new UploadValidationException("文件尚未上传完成，请稍后重试。");
        }

        if (!string.Equals(manifest.DisplayKind, expectedDisplayKind, StringComparison.OrdinalIgnoreCase))
        {
            throw new UploadValidationException("上传文件类型与表单不匹配，请重新选择文件。");
        }

        var sourcePath = GetCompletedPath(manifest, user);
        if (!File.Exists(sourcePath))
        {
            throw new UploadValidationException("上传文件临时数据不存在，请重新上传。");
        }

        var dateFolder = DateTime.UtcNow.ToString("yyyyMMdd");
        var uploadRoot = Path.Combine(environment.WebRootPath, "uploads", area, dateFolder);
        Directory.CreateDirectory(uploadRoot);
        var finalPath = Path.Combine(uploadRoot, manifest.StoredName);
        File.Move(sourcePath, finalPath, false);

        manifest.Consumed = true;
        await SaveManifestAsync(manifest, cancellationToken);
        TryDeleteDirectory(GetSessionDirectory(manifest.UploadId, user));

        return new ConsumedUpload(
            manifest.FileName,
            $"/uploads/{area}/{dateFolder}/{manifest.StoredName}",
            manifest.ContentType,
            manifest.FileSize,
            manifest.DisplayKind);
    }

    private async Task<UploadManifest> LoadManifestAsync(string uploadId, CurrentUser user, CancellationToken cancellationToken)
    {
        ValidateUploadId(uploadId);
        var manifestPath = GetManifestPath(uploadId, user);
        if (!File.Exists(manifestPath))
        {
            throw new UploadValidationException("上传任务不存在或已过期，请重新选择文件。");
        }

        await using var stream = File.OpenRead(manifestPath);
        var manifest = await JsonSerializer.DeserializeAsync<UploadManifest>(stream, JsonOptions, cancellationToken);
        if (manifest is null || manifest.UserId != user.Id || !string.Equals(manifest.UploadId, uploadId, StringComparison.Ordinal))
        {
            throw new UploadValidationException("上传任务无效，请重新选择文件。");
        }

        return manifest;
    }

    private async Task SaveManifestAsync(UploadManifest manifest, CancellationToken cancellationToken)
    {
        var manifestPath = GetManifestPath(manifest.UploadId, new CurrentUser(manifest.UserId, "", "", "User", false));
        await using var stream = File.Create(manifestPath);
        await JsonSerializer.SerializeAsync(stream, manifest, JsonOptions, cancellationToken);
    }

    private string GetSessionDirectory(string uploadId, CurrentUser user)
    {
        ValidateUploadId(uploadId);
        var root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "App_Data", "upload-sessions"));
        var userRoot = Path.GetFullPath(Path.Combine(root, user.Id.ToString()));
        var sessionDir = Path.GetFullPath(Path.Combine(userRoot, uploadId));
        if (!sessionDir.StartsWith(userRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new UploadValidationException("上传任务路径无效。");
        }

        return sessionDir;
    }

    private string GetManifestPath(string uploadId, CurrentUser user)
        => Path.Combine(GetSessionDirectory(uploadId, user), "manifest.json");

    private string GetCompletedPath(UploadManifest manifest, CurrentUser user)
        => Path.Combine(GetSessionDirectory(manifest.UploadId, user), manifest.StoredName);

    private string GetUploadingPath(UploadManifest manifest, CurrentUser user)
        => Path.Combine(GetSessionDirectory(manifest.UploadId, user), $"{manifest.StoredName}.uploading");

    private static string GetChunkMarkerPath(string sessionDir, int chunkIndex)
        => Path.Combine(sessionDir, $"{chunkIndex:D8}.ok");

    private static long GetExpectedChunkLength(UploadManifest manifest, int chunkIndex)
    {
        var offset = (long)chunkIndex * manifest.ChunkSizeBytes;
        return Math.Min(manifest.ChunkSizeBytes, manifest.FileSize - offset);
    }

    private static async Task<long> CopyLimitedAsync(Stream input, Stream output, long maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[1024 * 1024];
        long total = 0;
        while (true)
        {
            var remaining = maxBytes - total;
            if (remaining <= 0)
            {
                return total;
            }

            var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken);
            if (read == 0)
            {
                return total;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            total += read;
        }
    }

    private static IReadOnlyList<string> ReadTokens(IEnumerable<string?> tokens)
        => tokens
            .Select(token => token?.Trim() ?? "")
            .Where(token => token.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static string NormalizeDisplayKind(string? displayKind)
    {
        var kind = (displayKind ?? "").Trim().ToLowerInvariant();
        return kind switch
        {
            "image" => "image",
            "file" => "file",
            "source" => "source",
            _ => throw new UploadValidationException("上传类型无效，请重新选择文件。")
        };
    }

    private static void ValidateUploadId(string uploadId)
    {
        if (uploadId.Length is < 16 or > 80 || uploadId.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not '-' and not '_'))
        {
            throw new UploadValidationException("上传任务编号无效。");
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 尽力清理临时文件，忽略清理失败异常
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete upload session directory {Path}", path);
        }
    }

    private static UploadSessionResponse ToResponse(UploadManifest manifest)
        => new(manifest.UploadId, manifest.ChunkSizeBytes, manifest.TotalChunks, manifest.FileSize, manifest.FileName, manifest.DisplayKind);

    private static string FormatSize(long bytes)
        => bytes >= 1024L * 1024 * 1024
            ? $"{bytes / 1024d / 1024d / 1024d:0.#}GB"
            : $"{bytes / 1024d / 1024d:0.#}MB";

    private sealed class UploadManifest
    {
        public string UploadId { get; set; } = "";
        public int UserId { get; set; }
        public string FileName { get; set; } = "";
        public string StoredName { get; set; } = "";
        public string ContentType { get; set; } = "application/octet-stream";
        public string DisplayKind { get; set; } = "file";
        public long FileSize { get; set; }
        public long ChunkSizeBytes { get; set; }
        public int TotalChunks { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public bool Completed { get; set; }
        public bool Consumed { get; set; }
    }

    private sealed record ConsumedUpload(string FileName, string StoredPath, string ContentType, long FileSize, string DisplayKind);
}
