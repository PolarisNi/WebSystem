using System.Text;

namespace WebSystem.Tests;

public sealed class SpreadsheetLayoutMarkupTests
{
    [Fact]
    public void LuckysheetFooterControlsShareOneRow()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("--luckysheet-footer-height: 31px", styles);
        Assert.Contains("--luckysheet-status-width: 480px", styles);
        Assert.Contains("display: flex", styles);
        Assert.Contains("flex-direction: column", styles);
        Assert.Contains("overflow: hidden", styles);
        Assert.Contains(".sheet-page .luckysheet-grid-window", styles);
        Assert.Contains(".sheet-page #luckysheet-grid-window-1", styles);
        Assert.Contains(".sheet-page #luckysheet-scrollbar-x", styles);
        Assert.Contains(".sheet-page .luckysheet-sheet-area", styles);
        Assert.Contains(".sheet-page .luckysheet-stat-area", styles);
        Assert.Contains("right: var(--luckysheet-status-width) !important", styles);
        Assert.Contains("right: 0 !important", styles);
        Assert.Contains("height: var(--luckysheet-footer-height) !important", styles);
        Assert.Contains("left: 44px !important", styles);
        Assert.DoesNotContain("right: 12px !important", styles);
        Assert.Contains("width: auto !important", styles);
        Assert.Contains("body.table-body .app-shell", styles);
        Assert.Contains("--luckysheet-status-width: clamp(168px, 46vw, 480px)", styles);
        Assert.Contains("#luckysheet-zoom-content", styles);
        Assert.Contains("body #luckysheetcopyfor_sub", styles);
        Assert.Contains("body #luckysheet-copy-arraymore-confirm .luckysheet-cols-menuitem-content", styles);
        Assert.Contains("body #luckysheet-copy-diagonaloffset .luckysheet-cols-menuitem-content", styles);
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
