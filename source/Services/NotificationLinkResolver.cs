namespace WebSystem.Services;

/// <summary>
/// 消息通知跳转链接安全解析器，防止开放重定向
/// </summary>
public static class NotificationLinkResolver
{
    public static string Resolve(NotificationSummary item)
    {
        if (item.Kind is "document_invite" or "document_mention" && item.DocumentId.HasValue)
        {
            return $"/Document/{item.DocumentId.Value}";
        }

        if (item.PostId.HasValue)
        {
            return item.CommentId.HasValue
                ? $"/Post/{item.PostId.Value}#comment-{item.CommentId.Value}"
                : $"/Post/{item.PostId.Value}";
        }

        return "/Notifications";
    }
}
