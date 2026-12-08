namespace WebSystem.Services;

/// <summary>
/// 即时聊天纯业务规则（单聊唯一键、撤回时限、混排摘要、@提及解析、未读穿透及群管理权限校验）
/// </summary>
public static class ChatRules
{
    public static readonly TimeSpan RecallWindow = TimeSpan.FromMinutes(2);
    public const int MaxImagesPerMessage = 9;
    public const int MaxFilesPerMessage = 10;
    public const int MaxForwardMessages = 50;
    public const int MaxForwardTargets = 9;
    public const int MaxForwardNestingDepth = 5;
    public const int MaxForwardCommentLength = 500;

    /// <summary>
    /// 生成单聊唯一键，确保任意两位用户之间只存在一个私聊会话
    /// </summary>
    public static string BuildDirectKey(int userIdA, int userIdB)
    {
        if (userIdA <= 0 || userIdB <= 0 || userIdA == userIdB)
        {
            throw new ChatValidationException("无法与自己或无效用户发起私聊。");
        }

        var min = Math.Min(userIdA, userIdB);
        var max = Math.Max(userIdA, userIdB);
        return $"{min}:{max}";
    }

    /// <summary>
    /// 判断消息是否满足 2 分钟内本人撤回条件
    /// </summary>
    public static bool CanRecall(int senderId, int actorUserId, bool isRecalled, DateTime createdAtUtc, DateTime nowUtc)
    {
        if (senderId <= 0 || senderId != actorUserId || isRecalled)
        {
            return false;
        }

        if (nowUtc < createdAtUtc.AddSeconds(-5))
        {
            return false;
        }

        return (nowUtc - createdAtUtc) <= RecallWindow;
    }

    /// <summary>
    /// 归一化消息类型（支持 text / image / file / code / mixed / forward）
    /// </summary>
    public static string NormalizeMessageType(string? raw)
        => raw?.Trim().ToLowerInvariant() switch
        {
            "image" => "image",
            "file" => "file",
            "code" => "code",
            "mixed" => "mixed",
            "forward" => "forward",
            _ => "text"
        };

    /// <summary>
    /// 生成会话列表与引用回复使用的单行消息摘要（兼容原有单类型签名）
    /// </summary>
    public static string BuildPreviewText(string? messageType, string? content, bool isRecalled, string? codeLanguage, string? attachmentName)
    {
        if (isRecalled)
        {
            return "撤回了一条消息";
        }

        var type = messageType?.Trim().ToLowerInvariant() ?? "text";
        return type switch
        {
            "image" => "[图片]",
            "file" => string.IsNullOrWhiteSpace(attachmentName) ? "[文件]" : $"[文件] {attachmentName.Trim()}",
            "code" => BuildCodePreview(content, codeLanguage),
            "forward" => string.IsNullOrWhiteSpace(content) ? "[聊天记录]" : $"[聊天记录] {TruncateSingleLine(content, 42)}",
            _ => TruncateSingleLine(content, 60)
        };
    }

    /// <summary>
    /// 生成支持图文码混排与多附件的单行消息摘要
    /// </summary>
    public static string BuildRichPreviewText(
        string? messageType,
        string? textContent,
        bool isRecalled,
        string? codeContent,
        string? codeLanguage,
        int imageCount,
        int fileCount,
        string? firstFileName)
    {
        if (isRecalled)
        {
            return "撤回了一条消息";
        }

        var type = messageType?.Trim().ToLowerInvariant() ?? "text";
        if (type == "forward")
        {
            var bundleTitle = (textContent ?? "").Trim();
            return string.IsNullOrEmpty(bundleTitle)
                ? "[聊天记录]"
                : $"[聊天记录] {TruncateSingleLine(bundleTitle, 44)}";
        }

        var effectiveCode = !string.IsNullOrWhiteSpace(codeContent)
            ? codeContent
            : (type == "code" ? textContent : null);
        var effectiveText = type == "code" && string.IsNullOrWhiteSpace(codeContent)
            ? ""
            : (textContent ?? "").Trim();

        // 若仅为传统单一代码块，沿用含首行代码片段的紧凑摘要
        if (string.IsNullOrEmpty(effectiveText) && !string.IsNullOrWhiteSpace(effectiveCode) && imageCount <= 0 && fileCount <= 0)
        {
            return BuildCodePreview(effectiveCode, codeLanguage);
        }

        var parts = new List<string>(4);
        if (!string.IsNullOrEmpty(effectiveText))
        {
            parts.Add(TruncateSingleLine(effectiveText, 44));
        }

        if (imageCount == 1)
        {
            parts.Add("[图片]");
        }
        else if (imageCount > 1)
        {
            parts.Add($"[{imageCount}张图片]");
        }

        if (fileCount == 1)
        {
            parts.Add(string.IsNullOrWhiteSpace(firstFileName) ? "[文件]" : $"[文件] {firstFileName.Trim()}");
        }
        else if (fileCount > 1)
        {
            var head = string.IsNullOrWhiteSpace(firstFileName) ? "[文件]" : $"[文件] {firstFileName.Trim()}";
            parts.Add($"{head} (+{fileCount - 1}个文件)");
        }

        if (!string.IsNullOrWhiteSpace(effectiveCode))
        {
            var label = CodeLanguages.Label(string.IsNullOrWhiteSpace(codeLanguage) ? "text" : codeLanguage);
            parts.Add($"[代码 · {label}]");
        }

        if (parts.Count == 0)
        {
            return BuildPreviewText(type, textContent, false, codeLanguage, firstFileName);
        }

        return TruncateSingleLine(string.Join(" ", parts), 68);
    }

    /// <summary>
    /// 解析消息正文与提及请求中的有效被 @ 成员（自动排除发送者本人，且要求正文仍保留对应 @ 标记以允许用户手动删去取消）
    /// </summary>
    public static ChatMentionResolution ResolveMentionTargets(
        string? content,
        IReadOnlyCollection<int>? requestedUserIds,
        bool requestedMentionAll,
        bool isGroup,
        int senderId,
        IReadOnlyList<(int UserId, string DisplayName, string UserName)> members)
    {
        var text = content ?? "";
        if (string.IsNullOrWhiteSpace(text) || members.Count == 0)
        {
            return new ChatMentionResolution(false, []);
        }

        if (isGroup && (text.Contains("@所有人", StringComparison.Ordinal) || (requestedMentionAll && text.Contains("@all", StringComparison.OrdinalIgnoreCase))))
        {
            var everyone = members
                .Select(m => m.UserId)
                .Where(id => id > 0 && id != senderId)
                .Distinct()
                .OrderBy(id => id)
                .ToList();
            return new ChatMentionResolution(everyone.Count > 0, everyone);
        }

        var matched = new HashSet<int>();
        foreach (var member in members)
        {
            if (member.UserId <= 0 || member.UserId == senderId)
            {
                continue;
            }

            var hasDisplayToken = !string.IsNullOrWhiteSpace(member.DisplayName)
                && text.Contains($"@{member.DisplayName.Trim()}", StringComparison.OrdinalIgnoreCase);
            var hasUserToken = !string.IsNullOrWhiteSpace(member.UserName)
                && text.Contains($"@{member.UserName.Trim()}", StringComparison.OrdinalIgnoreCase);

            if (hasDisplayToken || hasUserToken)
            {
                matched.Add(member.UserId);
            }
        }

        return new ChatMentionResolution(false, matched.OrderBy(id => id).ToList());
    }

    /// <summary>
    /// 计算会话级展示未读数与全局导航栏强提醒贡献值（免打扰会话仅透传未读 @ 计数）
    /// </summary>
    public static ChatEffectiveUnread ComputeEffectiveUnread(
        int messageUnreadCount,
        bool manualUnread,
        bool isMuted,
        int unreadMentionCount)
    {
        var safeUnread = Math.Max(0, messageUnreadCount);
        var safeMention = Math.Max(0, unreadMentionCount);
        var convBadge = Math.Max(safeUnread, manualUnread ? 1 : 0);
        var globalContribution = isMuted ? safeMention : convBadge;
        return new ChatEffectiveUnread(convBadge, globalContribution);
    }

    /// <summary>
    /// 校验批量移出群成员权限并过滤掉操作人自身与群主本人（防误删）
    /// </summary>
    public static IReadOnlyList<int> ValidateBatchRemoveTargets(
        int actorUserId,
        string? actorRole,
        bool isAdmin,
        int? ownerUserId,
        IReadOnlyList<int>? targetUserIds)
    {
        if (!string.Equals(actorRole, "owner", StringComparison.OrdinalIgnoreCase) && !isAdmin)
        {
            throw new ChatValidationException("仅群主或系统管理员可以移出群成员。");
        }

        var cleaned = (targetUserIds ?? [])
            .Where(id => id > 0 && id != actorUserId && (!ownerUserId.HasValue || id != ownerUserId.Value))
            .Distinct()
            .ToList();

        if (cleaned.Count == 0)
        {
            throw new ChatValidationException("请选择可移出的群成员（不可移出自己或群主）。");
        }

        return cleaned;
    }

    /// <summary>
    /// 规范化群聊名称，留空时自动拼接前三位成员名称
    /// </summary>
    public static string NormalizeGroupTitle(string? raw, IReadOnlyList<string> memberNames)
    {
        var trimmed = (raw ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(trimmed))
        {
            return trimmed.Length > 60 ? trimmed[..60] : trimmed;
        }

        var names = memberNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(3)
            .ToList();
        var fallback = names.Count == 0 ? "新建群聊" : $"{string.Join("、", names)} 等群聊";
        return fallback.Length > 60 ? fallback[..60] : fallback;
    }

    /// <summary>
    /// 生成合并转发合集卡片标题：群聊为「{群名}」的聊天记录，私聊为 {A}与{B}的聊天记录
    /// </summary>
    public static string BuildForwardBundleTitle(string? conversationType, string? conversationTitle, IReadOnlyList<string> participantNames)
    {
        string rawTitle;
        if (string.Equals(conversationType, "group", StringComparison.OrdinalIgnoreCase))
        {
            var groupName = string.IsNullOrWhiteSpace(conversationTitle) ? "群聊" : conversationTitle.Trim();
            groupName = TruncateSingleLine(groupName, 36);
            rawTitle = $"「{groupName}」的聊天记录";
        }
        else
        {
            var names = (participantNames ?? [])
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim())
                .Distinct(StringComparer.Ordinal)
                .Take(2)
                .ToList();
            rawTitle = names.Count switch
            {
                2 => $"{names[0]}与{names[1]}的聊天记录",
                1 => $"{names[0]}的聊天记录",
                _ => "私聊的聊天记录"
            };
        }

        return rawTitle.Length > 110 ? rawTitle[..110] : rawTitle;
    }

    /// <summary>
    /// 生成合并转发卡片展示的前 4 行紧凑摘要
    /// </summary>
    public static IReadOnlyList<string> BuildForwardPreviewLines(
        IReadOnlyList<(string SenderName, string PreviewText)> items,
        int maxLines = 4)
    {
        if (items is null || items.Count == 0 || maxLines <= 0)
        {
            return [];
        }

        var list = new List<string>(Math.Min(items.Count, maxLines));
        foreach (var (sender, preview) in items.Take(maxLines))
        {
            var cleanSender = string.IsNullOrWhiteSpace(sender) ? "成员" : sender.Trim();
            var cleanPreview = string.IsNullOrWhiteSpace(preview) ? "[消息]" : TruncateSingleLine(preview, 44);
            list.Add($"{cleanSender}: {cleanPreview}");
        }

        return list;
    }

    /// <summary>
    /// 校验转发请求参数（模式、消息条数上限 50、目标会话上限 9、嵌套深度上限 5 及附带留言长度）
    /// </summary>
    public static string ValidateAndNormalizeForwardMode(
        string? rawMode,
        int messageCount,
        int targetCount,
        int maxSourceBundleDepth,
        string? comment)
    {
        var mode = string.Equals(rawMode?.Trim(), "separate", StringComparison.OrdinalIgnoreCase)
            ? "separate"
            : "merged";

        if (messageCount <= 0)
        {
            throw new ChatValidationException("请至少选择 1 条可转发的消息（已撤回或系统提示不可转发）。");
        }

        if (messageCount > MaxForwardMessages)
        {
            throw new ChatValidationException($"单次最多选择 {MaxForwardMessages} 条消息进行转发。");
        }

        if (targetCount <= 0)
        {
            throw new ChatValidationException("请至少选择 1 个转发目标会话或联系人。");
        }

        if (targetCount > MaxForwardTargets)
        {
            throw new ChatValidationException($"单次最多同时转发给 {MaxForwardTargets} 个会话或联系人。");
        }

        if (mode == "merged" && maxSourceBundleDepth >= MaxForwardNestingDepth)
        {
            throw new ChatValidationException($"合并转发的嵌套层级不能超过 {MaxForwardNestingDepth} 层，请改用逐条转发。");
        }

        if (!string.IsNullOrEmpty(comment) && comment.Trim().Length > MaxForwardCommentLength)
        {
            throw new ChatValidationException($"附带留言不能超过 {MaxForwardCommentLength} 个字符。");
        }

        return mode;
    }

    private static string BuildCodePreview(string? content, string? codeLanguage)
    {
        var label = CodeLanguages.Label(string.IsNullOrWhiteSpace(codeLanguage) ? "text" : codeLanguage);
        var firstLine = (content ?? "")
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => !string.IsNullOrEmpty(line)) ?? "";
        var snippet = TruncateSingleLine(firstLine, 36);
        return string.IsNullOrEmpty(snippet) ? $"[代码 · {label}]" : $"[代码 · {label}] {snippet}";
    }

    private static string TruncateSingleLine(string? value, int maxLength)
    {
        var single = (value ?? "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (single.Length <= maxLength)
        {
            return single;
        }

        return single[..maxLength] + "…";
    }
}
