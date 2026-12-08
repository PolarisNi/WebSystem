namespace WebSystem.Services;

/// <summary>
/// 文件上传大小与数量限制配置项
/// </summary>
public sealed class UploadOptions
{
    public long MaxRequestBodyBytes { get; set; } = 600L * 1024 * 1024;
    public long ChunkSizeBytes { get; set; } = 64L * 1024 * 1024;
    public long MaxImageBytes { get; set; } = 15L * 1024 * 1024;
    public long MaxFileBytes { get; set; } = 10L * 1024 * 1024 * 1024;
    public int MaxImagesPerPost { get; set; } = 15;
    public int MaxFilesPerPost { get; set; } = 10;
}
