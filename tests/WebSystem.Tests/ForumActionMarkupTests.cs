using System.Text;

namespace WebSystem.Tests;

public sealed class ForumActionMarkupTests
{
    [Fact]
    public void ReplyActionsUseUploadedReplyImageIcon()
    {
        var postPage = ReadRepoFile("source", "Pages", "Post.cshtml");
        var postsPage = ReadRepoFile("source", "Pages", "Posts.cshtml");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("class=\"reply-icon\"", postPage);
        Assert.Contains("class=\"reply-icon\"", postsPage);
        Assert.Contains("viewBox=\"0 0 1171 1024\"", postPage);
        Assert.Contains("viewBox=\"0 0 1171 1024\"", postsPage);
        Assert.Contains("fill: currentColor", styles);
        Assert.Contains("stroke: none", styles);
    }

    [Fact]
    public void DeleteActionsRequireConfirmationAndHaveHoverState()
    {
        var postPage = ReadRepoFile("source", "Pages", "Post.cshtml");
        var postsPage = ReadRepoFile("source", "Pages", "Posts.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("asp-page-handler=\"DeletePost\"", postPage);
        Assert.Contains("asp-page-handler=\"DeleteComment\"", postPage);
        Assert.Contains("asp-page-handler=\"Delete\"", postsPage);
        Assert.Contains("data-confirm=", postPage);
        Assert.Contains("data-confirm=", postsPage);
        Assert.Contains("data-confirm-title=", postPage);
        Assert.Contains("data-confirm-title=", postsPage);
        Assert.Contains("data-confirm-modal", scripts);
        Assert.Contains("confirmApproved", scripts);
        Assert.Contains(".app-confirm-modal", styles);
        Assert.Contains(".forum-canvas", styles);
        Assert.Contains(".post-gallery-block.is-single-image", styles);
        Assert.Contains(".link-button.danger:hover", styles);
        Assert.Contains("background: #fee2e2", styles);
    }

    [Fact]
    public void PostsPageActionsUseHeaderDeleteAndFooterLikeCommentDetailOrder()
    {
        var postsPage = ReadRepoFile("source", "Pages", "Posts.cshtml");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        var headIndex = postsPage.IndexOf("class=\"post-card-head\"", StringComparison.Ordinal);
        var deleteIndex = postsPage.IndexOf("asp-page-handler=\"Delete\"", StringComparison.Ordinal);
        var footerIndex = postsPage.IndexOf("post-card-footer", StringComparison.Ordinal);
        var likeIndex = postsPage.IndexOf("asp-page-handler=\"Like\"", StringComparison.Ordinal);
        var commentIndex = postsPage.IndexOf("aria-label=\"评论\"", StringComparison.Ordinal);
        var detailIndex = postsPage.IndexOf("class=\"post-detail-link\"", StringComparison.Ordinal);

        Assert.True(headIndex >= 0 && deleteIndex > headIndex && deleteIndex < footerIndex, "删除按钮应位于卡片右上角头部区域");
        Assert.True(likeIndex > footerIndex, "点赞按钮应位于卡片底部栏");
        Assert.True(commentIndex > likeIndex, "评论按钮应排在点赞按钮之后");
        Assert.True(detailIndex > commentIndex, "查看详情链接应排在评论按钮之后");
        Assert.Contains("<span>查看详情</span>", postsPage);
        Assert.Contains(".post-detail-link", styles);
    }

    [Fact]
    public void ComposerEmojiPanelFloatsAndPollOptionsCanBeRemovedUpToTen()
    {
        var postsPage = ReadRepoFile("source", "Pages", "Posts.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var pageModel = ReadRepoFile("source", "Pages", "Posts.cshtml.cs");

        Assert.Contains("data-poll-option-remove", postsPage);
        Assert.Contains("data-poll-option-remove", scripts);
        Assert.Contains("const maxPollOptions = 10", scripts);
        Assert.Contains("renumberPollOptions", scripts);
        Assert.Contains("positionEmojiPanel", scripts);
        Assert.Contains("--emoji-panel-left", styles);
        Assert.Contains("--emoji-panel-top", styles);
        Assert.Contains(".poll-option-remove", styles);
        Assert.Contains(".Take(10)", pageModel);
        Assert.DoesNotContain("length >= 4", scripts);
        Assert.DoesNotContain(".Take(4)", pageModel);
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
