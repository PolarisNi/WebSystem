using WebSystem.Services;

namespace WebSystem.Tests;

public sealed class NotificationLinkResolverTests
{
    [Fact]
    public void PostLikeNotificationLinksToPostDetail()
    {
        var notification = new NotificationSummary(
            1,
            "post_like",
            false,
            DateTime.UtcNow,
            42,
            null,
            null,
            "Alice",
            "Build update",
            "",
            null);

        var href = NotificationLinkResolver.Resolve(notification);

        Assert.Equal("/Post/42", href);
    }

    [Fact]
    public void CommentNotificationLinksToCommentAnchor()
    {
        var notification = new NotificationSummary(
            2,
            "post_comment",
            false,
            DateTime.UtcNow,
            7,
            99,
            null,
            "Alice",
            "Build update",
            "Looks good",
            null);

        var href = NotificationLinkResolver.Resolve(notification);

        Assert.Equal("/Post/7#comment-99", href);
    }

    [Fact]
    public void DocumentInviteNotificationLinksToDocument()
    {
        var notification = new NotificationSummary(
            3,
            "document_invite",
            false,
            DateTime.UtcNow,
            null,
            null,
            null,
            "Alice",
            "Plan sheet",
            "",
            12);

        var href = NotificationLinkResolver.Resolve(notification);

        Assert.Equal("/Document/12", href);
    }

    [Fact]
    public void DocumentMentionNotificationLinksToDocument()
    {
        var notification = new NotificationSummary(
            4,
            "document_mention",
            false,
            DateTime.UtcNow,
            null,
            null,
            null,
            "Alice",
            "Plan sheet",
            "",
            12);

        var href = NotificationLinkResolver.Resolve(notification);

        Assert.Equal("/Document/12", href);
    }
}
