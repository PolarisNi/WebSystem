using System.Text;
using WebSystem.Services;

namespace WebSystem.Tests;

public sealed class AvatarThemeTests
{
    [Fact]
    public void AvatarStylesExposePerUserFrameColor()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var adminService = ReadRepoFile("source", "Services", "AdminService.cs");
        var addUsersTemplate = ReadRepoFile("database", "03_AddUsers_Template.sql");
        var serverStyle = AvatarTheme.StyleFor(128);

        Assert.Contains("--avatar-bg:hsl(128, 68%, 42%)", serverStyle);
        Assert.Contains("--avatar-fg:#fff", serverStyle);
        Assert.Contains("--avatar-ring:hsl(128", serverStyle);
        Assert.Contains("--avatar-ring-soft:hsla(128", serverStyle);
        Assert.Contains("border: 2px solid var(--avatar-ring", styles);
        Assert.Contains("box-shadow: 0 0 0 4px var(--avatar-ring-soft", styles);
        Assert.Contains("border-color: var(--avatar-ring", styles);
        Assert.Contains("--avatar-ring:hsl(${safeHue}", scripts);
        Assert.Contains("--avatar-ring-soft:hsla(${safeHue}", scripts);
        Assert.Contains("AvatarHue", adminService);
        Assert.Contains("Random.Shared.Next(0, 360)", adminService);
        Assert.Contains("AvatarHue", addUsersTemplate);
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
