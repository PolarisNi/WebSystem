namespace WebSystem.Services;

/// <summary>
/// 即时聊天模块视图模型、数据传输记录与异常定义
/// </summary>
public sealed record ChatAttachmentDraft(
    string FileName,
    string StoredPath,
    string ContentType,
    long FileSize,
    string DisplayKind);

public sealed record ChatAttachmentView(
    int Id,
    string FileName,
    string ContentType,
    long FileSize,
    string DisplayKind,
    string PreviewUrl,
    string DownloadUrl);

public sealed record ChatReplyPreview(
    long MessageId,
    int SenderId,
    string SenderName,
    string MessageType,
    string PreviewText,
    bool IsRecalled);

public sealed record ChatMessageView(
    long Id,
    int ConversationId,
    int SenderId,
    string SenderName,
    string SenderUserName,
    string SenderInitial,
    int SenderAvatarHue,
    string MessageType,
    string Content,
    string? CodeContent,
    string? CodeLanguage,
    string? CodeLanguageLabel,
    ChatReplyPreview? ReplyTo,
    bool IsRecalled,
    DateTime CreatedAt,
    bool CanRecall,
    int ReadByCount,
    int OtherMemberCount,
    IReadOnlyList<ChatAttachmentView> Attachments,
    IReadOnlyList<int> MentionedUserIds,
    bool IsMentionAll,
    bool SenderIsOnline = false,
    ChatForwardPreview? ForwardBundle = null);

public sealed record ChatForwardPreview(
    long BundleId,
    string Title,
    int ItemCount,
    IReadOnlyList<string> PreviewLines);

public sealed record ChatForwardItemView(
    long Id,
    int SortOrder,
    int OriginalSenderId,
    string SenderName,
    string SenderUserName,
    string SenderInitial,
    int SenderAvatarHue,
    string MessageType,
    string Content,
    string? CodeContent,
    string? CodeLanguage,
    string? CodeLanguageLabel,
    DateTime OriginalCreatedAt,
    IReadOnlyList<ChatAttachmentView> Attachments,
    ChatForwardPreview? NestedForward);

public sealed record ChatForwardBundleDetail(
    long BundleId,
    string Title,
    int ItemCount,
    DateTime CreatedAt,
    IReadOnlyList<ChatForwardItemView> Items);

public sealed record ChatForwardTargetResult(
    int ConversationId,
    IReadOnlyList<ChatMessageView> Messages,
    IReadOnlyList<int> MemberUserIds);

public sealed record ChatMemberView(
    int UserId,
    string UserName,
    string DisplayName,
    string Initial,
    int AvatarHue,
    string Role,
    bool IsOnline,
    long LastReadMessageId);

public sealed record ChatMessageReadStatus(
    long MessageId,
    int ReadCount,
    int UnreadCount,
    IReadOnlyList<ChatMemberView> ReadMembers,
    IReadOnlyList<ChatMemberView> UnreadMembers);

public sealed record ChatUserOption(
    int Id,
    string UserName,
    string DisplayName,
    string Initial,
    int AvatarHue,
    bool IsOnline);

public sealed record ChatUserCardView(
    int UserId,
    string UserName,
    string DisplayName,
    string Initial,
    int AvatarHue,
    string SystemRole,
    bool IsActive,
    bool IsOnline,
    bool IsInConversation,
    string? ConversationRole);

public sealed record ChatConversationSummary(
    int Id,
    string Type,
    string Title,
    string Initial,
    int AvatarHue,
    int? PeerUserId,
    string? PeerUserName,
    bool IsOnline,
    int MemberCount,
    int OnlineCount,
    string MyRole,
    long? LastMessageId,
    string LastMessagePreview,
    string? LastMessageSenderName,
    DateTime LastMessageAt,
    int UnreadCount,
    long MyLastReadMessageId,
    bool IsPinned,
    DateTime? PinnedAt,
    bool IsMuted,
    bool ManualUnread,
    int UnreadMentionCount,
    IReadOnlyList<long> UnreadMentionMessageIds);

public sealed record ChatSearchHit(
    int ConversationId,
    string ConversationTitle,
    string ConversationType,
    long MessageId,
    int SenderId,
    string SenderName,
    string MessageType,
    string Snippet,
    DateTime CreatedAt);

public sealed record ChatMentionAlert(
    int ConversationId,
    string ConversationTitle,
    string ConversationType,
    long MessageId,
    int SenderId,
    string SenderName,
    string PreviewText,
    bool IsMentionAll);

public sealed record ChatSendResult(
    ChatMessageView Message,
    IReadOnlyList<int> MemberUserIds,
    IReadOnlyList<int> MentionedUserIds,
    ChatMentionAlert? MentionAlert);

public sealed record ChatRecallResult(
    int ConversationId,
    long MessageId,
    int SenderId,
    string SenderName,
    string? RecalledText,
    IReadOnlyList<int> MemberUserIds);

public sealed record ChatReadReceipt(
    int ConversationId,
    int UserId,
    long LastReadMessageId,
    IReadOnlyList<int> MemberUserIds);

public sealed record ChatAttachmentDownload(
    int Id,
    int ConversationId,
    string FileName,
    string StoredPath,
    string ContentType,
    string DisplayKind);

public sealed record ChatMentionResolution(
    bool IsMentionAll,
    IReadOnlyList<int> MentionedUserIds);

public sealed record ChatEffectiveUnread(
    int ConversationBadgeCount,
    int GlobalNavContribution);

public sealed class ChatValidationException(string message) : Exception(message);
