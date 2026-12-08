using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using WebSystem.Data;

namespace WebSystem.Services;

/// <summary>
/// 即时聊天核心业务服务（会话管理、图文码混排收发、游标与上下文分页、撤回重编、单向删除、@提醒、置顶/免打扰/标未读/隐藏及进阶群管理）
/// </summary>
public sealed class ChatService(AppDb db, OnlinePresenceService presence, ChunkUploadService chunkUploads)
{
    private const int MaxMessageLength = 10000;
    private const int MaxCodeLength = 60000;

    private sealed record RawMessageRow(
        long Id,
        int ConvId,
        int SenderId,
        string SenderName,
        string SenderUserName,
        int SenderHue,
        string Type,
        string Content,
        string? CodeContent,
        string? CodeLang,
        long? ReplyToId,
        bool IsRecalled,
        DateTime CreatedAt,
        long? ForwardBundleId = null);

    private sealed record RawAttachmentMeta(
        string FileName,
        string StoredPath,
        string ContentType,
        long FileSize,
        string DisplayKind,
        int SortOrder);

    /// <summary>
    /// 统计当前用户全部可见会话的强提醒未读总数（免打扰会话仅透传未读 @ 计数，手动标未读计 1）
    /// </summary>
    public async Task<int> GetTotalUnreadCountAsync(int userId)
    {
        if (userId <= 0)
        {
            return 0;
        }

        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT cm.IsMuted,
       cm.ManualUnread,
       (
           SELECT COUNT(1)
           FROM ChatMessages um
           WHERE um.ConversationId = cm.ConversationId
             AND um.Id > cm.LastReadMessageId
             AND um.SenderId <> @UserId
             AND um.MessageType <> N'system'
             AND um.IsRecalled = 0
             AND NOT EXISTS (
                 SELECT 1 FROM ChatMessageDeletions d
                 WHERE d.MessageId = um.Id AND d.UserId = @UserId
             )
       ) AS UnreadMsgCnt,
       (
           SELECT COUNT(1)
           FROM ChatMessageMentions mm
           JOIN ChatMessages m2 ON m2.Id = mm.MessageId
           WHERE mm.ConversationId = cm.ConversationId
             AND mm.MentionedUserId = @UserId
             AND mm.IsRead = 0
             AND m2.IsRecalled = 0
             AND NOT EXISTS (
                 SELECT 1 FROM ChatMessageDeletions d2
                 WHERE d2.MessageId = mm.MessageId AND d2.UserId = @UserId
             )
       ) AS UnreadMentionCnt
FROM ChatMembers cm
WHERE cm.UserId = @UserId
  AND cm.HiddenAt IS NULL;
""";
        command.Parameters.AddWithValue("@UserId", userId);

        var total = 0;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var isMuted = reader.GetBoolean(0);
            var manualUnread = reader.GetBoolean(1);
            var msgUnread = reader.GetInt32(2);
            var mentionUnread = reader.GetInt32(3);
            total += ChatRules.ComputeEffectiveUnread(msgUnread, manualUnread, isMuted, mentionUnread).GlobalNavContribution;
        }

        return total;
    }

    /// <summary>
    /// 获取聊天成员实时名片信息（含在线状态、工号、系统角色及在指定会话中的群内身份）
    /// </summary>
    public async Task<ChatUserCardView> GetUserCardAsync(CurrentUser viewer, int targetUserId, int? conversationId = null)
    {
        if (targetUserId <= 0)
        {
            throw new ChatValidationException("无效的成员编号。");
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        await using var connection = db.OpenConnection();

        int id;
        string userName;
        string displayName;
        string systemRole;
        bool isActive;
        int hue;
        await using (var userCmd = connection.CreateCommand())
        {
            userCmd.CommandText = """
SELECT Id, UserName, DisplayName, Role, IsActive, ISNULL(AvatarHue, 204)
FROM Users
WHERE Id = @TargetId;
""";
            userCmd.Parameters.AddWithValue("@TargetId", targetUserId);
            await using var reader = await userCmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                throw new ChatValidationException("未找到该成员信息。");
            }

            id = reader.GetInt32(0);
            userName = reader.GetString(1);
            displayName = reader.GetString(2);
            systemRole = reader.GetString(3);
            isActive = reader.GetBoolean(4);
            hue = reader.GetInt32(5);
        }

        var isInConversation = false;
        string? conversationRole = null;
        if (conversationId.HasValue && conversationId.Value > 0)
        {
            await EnsureMemberAsync(connection, conversationId.Value, viewer.Id);
            await using var memCmd = connection.CreateCommand();
            memCmd.CommandText = "SELECT MemberRole FROM ChatMembers WHERE ConversationId = @ConvId AND UserId = @TargetId;";
            memCmd.Parameters.AddWithValue("@ConvId", conversationId.Value);
            memCmd.Parameters.AddWithValue("@TargetId", targetUserId);
            var roleObj = await memCmd.ExecuteScalarAsync();
            if (roleObj is string roleStr && !string.IsNullOrWhiteSpace(roleStr))
            {
                isInConversation = true;
                conversationRole = roleStr;
            }
        }

        return new ChatUserCardView(
            id,
            userName,
            displayName,
            AvatarTheme.InitialFor(displayName, userName),
            hue,
            systemRole,
            isActive,
            onlineIds.Contains(id),
            isInConversation,
            conversationRole);
    }

    /// <summary>
    /// 获取可发起聊天的启用成员列表，并标注实时在线状态
    /// </summary>
    public async Task<IReadOnlyList<ChatUserOption>> GetContactsAsync(CurrentUser user)
    {
        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, UserName, DisplayName, ISNULL(AvatarHue, 204)
FROM Users
WHERE IsActive = 1 AND Id <> @UserId
ORDER BY DisplayName, UserName;
""";
        command.Parameters.AddWithValue("@UserId", user.Id);
        var list = new List<ChatUserOption>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt32(0);
            var userName = reader.GetString(1);
            var displayName = reader.GetString(2);
            var hue = reader.GetInt32(3);
            list.Add(new ChatUserOption(
                id,
                userName,
                displayName,
                AvatarTheme.InitialFor(displayName, userName),
                hue,
                onlineIds.Contains(id)));
        }

        return list
            .OrderByDescending(item => item.IsOnline)
            .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 获取当前用户可见的所有会话列表，置顶优先、其次按最近活跃时间倒序排列
    /// </summary>
    public async Task<IReadOnlyList<ChatConversationSummary>> GetConversationsAsync(CurrentUser user)
    {
        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        await using var connection = db.OpenConnection();

        var rows = new List<(
            int Id,
            string Type,
            string? Title,
            long? EffectiveLastMessageId,
            DateTime EffectiveLastMessageAt,
            string MyRole,
            long MyLastRead,
            int UnreadCount,
            int MemberCount,
            bool IsPinned,
            DateTime? PinnedAt,
            bool IsMuted,
            bool ManualUnread)>();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
SELECT c.Id,
       c.ConversationType,
       c.Title,
       latestMsg.Id AS EffectiveLastMessageId,
       ISNULL(latestMsg.CreatedAt, c.CreatedAt) AS EffectiveLastMessageAt,
       cm.MemberRole,
       cm.LastReadMessageId,
       (
           SELECT COUNT(1)
           FROM ChatMessages um
           WHERE um.ConversationId = c.Id
             AND um.Id > cm.LastReadMessageId
             AND um.SenderId <> @UserId
             AND um.MessageType <> N'system'
             AND um.IsRecalled = 0
             AND NOT EXISTS (
                 SELECT 1 FROM ChatMessageDeletions d
                 WHERE d.MessageId = um.Id AND d.UserId = @UserId
             )
       ) AS UnreadCount,
       (
           SELECT COUNT(1)
           FROM ChatMembers mc
           WHERE mc.ConversationId = c.Id
       ) AS MemberCount,
       cm.IsPinned,
       cm.PinnedAt,
       cm.IsMuted,
       cm.ManualUnread
FROM ChatMembers cm
JOIN ChatConversations c ON c.Id = cm.ConversationId
OUTER APPLY (
    SELECT TOP 1 m.Id, m.CreatedAt
    FROM ChatMessages m
    WHERE m.ConversationId = c.Id
      AND NOT EXISTS (
          SELECT 1 FROM ChatMessageDeletions d
          WHERE d.MessageId = m.Id AND d.UserId = @UserId
      )
    ORDER BY m.Id DESC
) latestMsg
WHERE cm.UserId = @UserId
  AND cm.HiddenAt IS NULL
ORDER BY cm.IsPinned DESC, cm.PinnedAt DESC, ISNULL(latestMsg.CreatedAt, c.LastMessageAt) DESC, c.Id DESC;
""";
            command.Parameters.AddWithValue("@UserId", user.Id);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rows.Add((
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc),
                    reader.GetString(5),
                    reader.GetInt64(6),
                    reader.GetInt32(7),
                    reader.GetInt32(8),
                    reader.GetBoolean(9),
                    reader.IsDBNull(10) ? null : DateTime.SpecifyKind(reader.GetDateTime(10), DateTimeKind.Utc),
                    reader.GetBoolean(11),
                    reader.GetBoolean(12)));
            }
        }

        if (rows.Count == 0)
        {
            return [];
        }

        var convIds = rows.Select(r => r.Id).ToList();
        var membersByConv = await LoadMembersLookupAsync(connection, convIds, onlineIds);
        var lastMessageIds = rows.Where(r => r.EffectiveLastMessageId.HasValue).Select(r => r.EffectiveLastMessageId!.Value).Distinct().ToList();
        var lastMessages = await LoadMessagePreviewsAsync(connection, lastMessageIds);
        var unreadMentionsByConv = await LoadUnreadMentionsByConversationAsync(connection, user.Id, convIds);

        var result = new List<ChatConversationSummary>(rows.Count);
        foreach (var row in rows)
        {
            membersByConv.TryGetValue(row.Id, out var members);
            members ??= [];

            string title;
            string initial;
            int avatarHue;
            int? peerUserId = null;
            string? peerUserName = null;
            bool isOnline;
            int onlineCount = members.Count(m => m.IsOnline);

            if (string.Equals(row.Type, "direct", StringComparison.OrdinalIgnoreCase))
            {
                var peer = members.FirstOrDefault(m => m.UserId != user.Id) ?? members.FirstOrDefault();
                peerUserId = peer?.UserId;
                peerUserName = peer?.UserName;
                title = peer?.DisplayName ?? "私聊会话";
                initial = peer?.Initial ?? "?";
                avatarHue = peer?.AvatarHue ?? 204;
                isOnline = peer?.IsOnline ?? false;
            }
            else
            {
                title = string.IsNullOrWhiteSpace(row.Title) ? "群聊会话" : row.Title!;
                initial = AvatarTheme.InitialFor(title);
                avatarHue = AvatarTheme.HueFor($"group:{row.Id}:{title}");
                isOnline = members.Any(m => m.UserId != user.Id && m.IsOnline);
            }

            string lastPreview = "暂无消息";
            string? lastSenderName = null;
            if (row.EffectiveLastMessageId.HasValue && lastMessages.TryGetValue(row.EffectiveLastMessageId.Value, out var preview))
            {
                lastPreview = preview.PreviewText;
                // 系统消息本身已含操作者姓名（如“张三 创建了群聊…”），避免左侧预览重复拼接发送者前缀
                lastSenderName = string.Equals(preview.MessageType, "system", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : preview.SenderName;
            }

            var mentionIds = unreadMentionsByConv.GetValueOrDefault(row.Id) ?? [];
            var effectiveUnread = ChatRules.ComputeEffectiveUnread(row.UnreadCount, row.ManualUnread, row.IsMuted, mentionIds.Count);

            result.Add(new ChatConversationSummary(
                row.Id,
                row.Type,
                title,
                initial,
                avatarHue,
                peerUserId,
                peerUserName,
                isOnline,
                row.MemberCount,
                onlineCount,
                row.MyRole,
                row.EffectiveLastMessageId,
                lastPreview,
                lastSenderName,
                row.EffectiveLastMessageAt,
                effectiveUnread.ConversationBadgeCount,
                row.MyLastRead,
                row.IsPinned,
                row.PinnedAt,
                row.IsMuted,
                row.ManualUnread,
                mentionIds.Count,
                mentionIds));
        }

        return result;
    }

    /// <summary>
    /// 若用户属于指定会话且该会话处于隐藏态，将其恢复显示（用于直达路由跳转）
    /// </summary>
    public async Task UnhideConversationIfMemberAsync(CurrentUser user, int conversationId)
    {
        await using var connection = db.OpenConnection();
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE ChatMembers SET HiddenAt = NULL WHERE ConversationId = @ConvId AND UserId = @UserId AND HiddenAt IS NOT NULL;";
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@UserId", user.Id);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// 发起或复用与目标成员的 1v1 私聊会话（若此前已隐藏则自动恢复显示）
    /// </summary>
    public async Task<ChatConversationSummary> EnsureDirectConversationAsync(CurrentUser user, int targetUserId)
    {
        var directKey = ChatRules.BuildDirectKey(user.Id, targetUserId);
        await using var connection = db.OpenConnection();

        await using (var checkCmd = connection.CreateCommand())
        {
            checkCmd.CommandText = "SELECT COUNT(1) FROM Users WHERE Id = @TargetId AND IsActive = 1;";
            checkCmd.Parameters.AddWithValue("@TargetId", targetUserId);
            if (Convert.ToInt32(await checkCmd.ExecuteScalarAsync()) == 0)
            {
                throw new ChatValidationException("对方账号不存在或已停用。");
            }
        }

        int? existingId = null;
        await using (var findCmd = connection.CreateCommand())
        {
            findCmd.CommandText = "SELECT Id FROM ChatConversations WHERE DirectKey = @DirectKey;";
            findCmd.Parameters.AddWithValue("@DirectKey", directKey);
            var scalar = await findCmd.ExecuteScalarAsync();
            if (scalar is not null && scalar != DBNull.Value)
            {
                existingId = Convert.ToInt32(scalar);
            }
        }

        if (!existingId.HasValue)
        {
            try
            {
                await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
                await using (var insertConv = connection.CreateCommand())
                {
                    insertConv.Transaction = tx;
                    insertConv.CommandText = """
INSERT INTO ChatConversations(ConversationType, DirectKey, Title, CreatedBy)
OUTPUT INSERTED.Id
VALUES(N'direct', @DirectKey, NULL, @CreatedBy);
""";
                    insertConv.Parameters.AddWithValue("@DirectKey", directKey);
                    insertConv.Parameters.AddWithValue("@CreatedBy", user.Id);
                    existingId = Convert.ToInt32(await insertConv.ExecuteScalarAsync());
                }

                await using (var insertMembers = connection.CreateCommand())
                {
                    insertMembers.Transaction = tx;
                    insertMembers.CommandText = """
INSERT INTO ChatMembers(ConversationId, UserId, MemberRole)
VALUES(@ConvId, @UserA, N'member'), (@ConvId, @UserB, N'member');
""";
                    insertMembers.Parameters.AddWithValue("@ConvId", existingId.Value);
                    insertMembers.Parameters.AddWithValue("@UserA", user.Id);
                    insertMembers.Parameters.AddWithValue("@UserB", targetUserId);
                    await insertMembers.ExecuteNonQueryAsync();
                }

                await tx.CommitAsync();
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                await using var retryCmd = connection.CreateCommand();
                retryCmd.CommandText = "SELECT Id FROM ChatConversations WHERE DirectKey = @DirectKey;";
                retryCmd.Parameters.AddWithValue("@DirectKey", directKey);
                existingId = Convert.ToInt32(await retryCmd.ExecuteScalarAsync());
            }
        }
        else
        {
            await using var unhideCmd = connection.CreateCommand();
            unhideCmd.CommandText = "UPDATE ChatMembers SET HiddenAt = NULL WHERE ConversationId = @ConvId AND UserId = @UserId;";
            unhideCmd.Parameters.AddWithValue("@ConvId", existingId.Value);
            unhideCmd.Parameters.AddWithValue("@UserId", user.Id);
            await unhideCmd.ExecuteNonQueryAsync();
        }

        var conversations = await GetConversationsAsync(user);
        return conversations.First(c => c.Id == existingId!.Value);
    }

    /// <summary>
    /// 创建群聊会话并写入系统创建提示消息
    /// </summary>
    public async Task<(ChatConversationSummary Conversation, IReadOnlyList<int> MemberUserIds)> CreateGroupConversationAsync(
        CurrentUser user,
        string? title,
        IReadOnlyList<int> memberUserIds)
    {
        var requestedIds = (memberUserIds ?? [])
            .Where(id => id > 0 && id != user.Id)
            .Distinct()
            .ToList();
        if (requestedIds.Count == 0)
        {
            throw new ChatValidationException("请至少选择一位其他成员创建群聊。");
        }

        await using var connection = db.OpenConnection();
        var validMembers = new List<(int Id, string DisplayName)>();
        var idParams = string.Join(", ", requestedIds.Select((_, idx) => $"@U{idx}"));
        await using (var checkCmd = connection.CreateCommand())
        {
            checkCmd.CommandText = $"SELECT Id, DisplayName FROM Users WHERE IsActive = 1 AND Id IN ({idParams}) ORDER BY Id;";
            for (var i = 0; i < requestedIds.Count; i++)
            {
                checkCmd.Parameters.AddWithValue($"@U{i}", requestedIds[i]);
            }

            await using var reader = await checkCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                validMembers.Add((reader.GetInt32(0), reader.GetString(1)));
            }
        }

        if (validMembers.Count == 0)
        {
            throw new ChatValidationException("所选成员均不可用。");
        }

        var nameCandidates = new List<string> { user.DisplayName };
        nameCandidates.AddRange(validMembers.Select(m => m.DisplayName));
        var normalizedTitle = ChatRules.NormalizeGroupTitle(title, nameCandidates);

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        int convId;
        await using (var insertConv = connection.CreateCommand())
        {
            insertConv.Transaction = tx;
            insertConv.CommandText = """
INSERT INTO ChatConversations(ConversationType, DirectKey, Title, CreatedBy)
OUTPUT INSERTED.Id
VALUES(N'group', NULL, @Title, @CreatedBy);
""";
            insertConv.Parameters.AddWithValue("@Title", normalizedTitle);
            insertConv.Parameters.AddWithValue("@CreatedBy", user.Id);
            convId = Convert.ToInt32(await insertConv.ExecuteScalarAsync());
        }

        var allMemberIds = new List<int> { user.Id };
        allMemberIds.AddRange(validMembers.Select(m => m.Id));

        foreach (var memberId in allMemberIds)
        {
            await using var insertMember = connection.CreateCommand();
            insertMember.Transaction = tx;
            insertMember.CommandText = """
INSERT INTO ChatMembers(ConversationId, UserId, MemberRole)
VALUES(@ConvId, @UserId, @Role);
""";
            insertMember.Parameters.AddWithValue("@ConvId", convId);
            insertMember.Parameters.AddWithValue("@UserId", memberId);
            insertMember.Parameters.AddWithValue("@Role", memberId == user.Id ? "owner" : "member");
            await insertMember.ExecuteNonQueryAsync();
        }

        await InsertSystemMessageInTxAsync(connection, tx, convId, user.Id, $"{user.DisplayName} 创建了群聊「{normalizedTitle}」");
        await tx.CommitAsync();

        var conversations = await GetConversationsAsync(user);
        return (conversations.First(c => c.Id == convId), allMemberIds);
    }

    /// <summary>
    /// 获取会话成员明细列表
    /// </summary>
    public async Task<IReadOnlyList<ChatMemberView>> GetMembersAsync(CurrentUser user, int conversationId)
    {
        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);

        var lookup = await LoadMembersLookupAsync(connection, [conversationId], onlineIds);
        return lookup.TryGetValue(conversationId, out var members) ? members : [];
    }

    /// <summary>
    /// 获取指定消息的已读 / 未读成员明细列表（排除消息发送者本人）
    /// </summary>
    public async Task<ChatMessageReadStatus> GetMessageReadStatusAsync(CurrentUser user, int conversationId, long messageId)
    {
        if (messageId <= 0)
        {
            throw new ChatValidationException("无效的消息编号。");
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);

        int senderId;
        await using (var msgCmd = connection.CreateCommand())
        {
            msgCmd.CommandText = "SELECT SenderId FROM ChatMessages WHERE Id = @MsgId AND ConversationId = @ConvId;";
            msgCmd.Parameters.AddWithValue("@MsgId", messageId);
            msgCmd.Parameters.AddWithValue("@ConvId", conversationId);
            var scalar = await msgCmd.ExecuteScalarAsync();
            if (scalar is null || scalar == DBNull.Value)
            {
                throw new ChatValidationException("目标消息不存在或已删除。");
            }

            senderId = Convert.ToInt32(scalar);
        }

        var lookup = await LoadMembersLookupAsync(connection, [conversationId], onlineIds);
        var members = lookup.TryGetValue(conversationId, out var list) ? list : [];
        var others = members.Where(m => m.UserId != senderId).ToList();

        var readMembers = others
            .Where(m => m.LastReadMessageId >= messageId)
            .OrderByDescending(m => m.IsOnline)
            .ThenBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var unreadMembers = others
            .Where(m => m.LastReadMessageId < messageId)
            .OrderByDescending(m => m.IsOnline)
            .ThenBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ChatMessageReadStatus(
            messageId,
            readMembers.Count,
            unreadMembers.Count,
            readMembers,
            unreadMembers);
    }

    /// <summary>
    /// 重命名群聊名称（群主或管理员可操作）
    /// </summary>
    public async Task<IReadOnlyList<int>> RenameGroupAsync(CurrentUser user, int conversationId, string? title)
    {
        var trimmed = (title ?? "").Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ChatValidationException("群聊名称不能为空。");
        }

        if (trimmed.Length > 60)
        {
            throw new ChatValidationException("群聊名称不能超过 60 个字符。");
        }

        await using var connection = db.OpenConnection();
        var (convType, role) = await EnsureMemberWithMetaAsync(connection, conversationId, user.Id);
        if (!string.Equals(convType, "group", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChatValidationException("仅群聊支持修改名称。");
        }

        if (role != "owner" && !user.IsAdmin)
        {
            throw new ChatValidationException("仅群主或管理员可以修改群名称。");
        }

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = tx;
            updateCmd.CommandText = "UPDATE ChatConversations SET Title = @Title WHERE Id = @ConvId;";
            updateCmd.Parameters.AddWithValue("@Title", trimmed);
            updateCmd.Parameters.AddWithValue("@ConvId", conversationId);
            await updateCmd.ExecuteNonQueryAsync();
        }

        await InsertSystemMessageInTxAsync(connection, tx, conversationId, user.Id, $"{user.DisplayName} 将群名称修改为「{trimmed}」");
        await tx.CommitAsync();

        return await GetMemberUserIdsAsync(conversationId);
    }

    /// <summary>
    /// 向群聊中批量添加新成员
    /// </summary>
    public async Task<IReadOnlyList<int>> AddGroupMembersAsync(CurrentUser user, int conversationId, IReadOnlyList<int> userIds)
    {
        var candidateIds = (userIds ?? []).Where(id => id > 0).Distinct().ToList();
        if (candidateIds.Count == 0)
        {
            throw new ChatValidationException("请选择要邀请的成员。");
        }

        await using var connection = db.OpenConnection();
        var (convType, _) = await EnsureMemberWithMetaAsync(connection, conversationId, user.Id);
        if (!string.Equals(convType, "group", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChatValidationException("私聊不支持添加成员。");
        }

        var existingIds = (await LoadMemberIdsAsync(connection, conversationId)).ToHashSet();
        var toAddIds = candidateIds.Where(id => !existingIds.Contains(id)).ToList();
        if (toAddIds.Count == 0)
        {
            return existingIds.ToList();
        }

        var addedUsers = new List<(int Id, string DisplayName)>();
        var idParams = string.Join(", ", toAddIds.Select((_, idx) => $"@A{idx}"));
        await using (var queryCmd = connection.CreateCommand())
        {
            queryCmd.CommandText = $"SELECT Id, DisplayName FROM Users WHERE IsActive = 1 AND Id IN ({idParams});";
            for (var i = 0; i < toAddIds.Count; i++)
            {
                queryCmd.Parameters.AddWithValue($"@A{i}", toAddIds[i]);
            }

            await using var reader = await queryCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                addedUsers.Add((reader.GetInt32(0), reader.GetString(1)));
            }
        }

        if (addedUsers.Count == 0)
        {
            throw new ChatValidationException("所选成员不存在或未启用。");
        }

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        foreach (var member in addedUsers)
        {
            await using var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = tx;
            insertCmd.CommandText = """
IF NOT EXISTS (SELECT 1 FROM ChatMembers WHERE ConversationId = @ConvId AND UserId = @UserId)
    INSERT INTO ChatMembers(ConversationId, UserId, MemberRole) VALUES(@ConvId, @UserId, N'member');
""";
            insertCmd.Parameters.AddWithValue("@ConvId", conversationId);
            insertCmd.Parameters.AddWithValue("@UserId", member.Id);
            await insertCmd.ExecuteNonQueryAsync();
        }

        var joinedNames = string.Join("、", addedUsers.Select(m => m.DisplayName));
        await InsertSystemMessageInTxAsync(connection, tx, conversationId, user.Id, $"{user.DisplayName} 邀请了 {joinedNames} 加入群聊");
        await tx.CommitAsync();

        return await GetMemberUserIdsAsync(conversationId);
    }

    /// <summary>
    /// 移出单个群聊成员或主动退出群聊（群主退出时自动移交群主给最早加入的成员）
    /// </summary>
    public async Task<IReadOnlyList<int>> RemoveGroupMemberAsync(CurrentUser user, int conversationId, int targetUserId)
    {
        await using var connection = db.OpenConnection();
        var (convType, actorRole) = await EnsureMemberWithMetaAsync(connection, conversationId, user.Id);
        if (!string.Equals(convType, "group", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChatValidationException("私聊不支持移除或退出成员。");
        }

        var isSelfLeave = targetUserId == user.Id;
        if (!isSelfLeave && actorRole != "owner" && !user.IsAdmin)
        {
            throw new ChatValidationException("仅群主或管理员可以移出其他成员。");
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        var members = (await LoadMembersLookupAsync(connection, [conversationId], onlineIds)).GetValueOrDefault(conversationId) ?? [];
        var targetMember = members.FirstOrDefault(m => m.UserId == targetUserId)
            ?? throw new ChatValidationException("该成员不在当前群聊中。");

        if (!isSelfLeave && targetMember.Role == "owner")
        {
            throw new ChatValidationException("不可直接移出当前群主，请先转让群主。");
        }

        var affectedIds = members.Select(m => m.UserId).Distinct().ToList();

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var deleteCmd = connection.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = """
DELETE FROM ChatMessageMentions WHERE ConversationId = @ConvId AND MentionedUserId = @TargetId;
DELETE FROM ChatMembers WHERE ConversationId = @ConvId AND UserId = @TargetId;
""";
            deleteCmd.Parameters.AddWithValue("@ConvId", conversationId);
            deleteCmd.Parameters.AddWithValue("@TargetId", targetUserId);
            await deleteCmd.ExecuteNonQueryAsync();
        }

        var remaining = members.Where(m => m.UserId != targetUserId).ToList();
        if (remaining.Count == 0)
        {
            await DeleteEntireConversationInTxAsync(connection, tx, conversationId);
            await tx.CommitAsync();
            return affectedIds;
        }

        if (targetMember.Role == "owner" && remaining.All(m => m.Role != "owner"))
        {
            await using var promoteCmd = connection.CreateCommand();
            promoteCmd.Transaction = tx;
            promoteCmd.CommandText = "UPDATE ChatMembers SET MemberRole = N'owner' WHERE ConversationId = @ConvId AND UserId = @NextOwnerId;";
            promoteCmd.Parameters.AddWithValue("@ConvId", conversationId);
            promoteCmd.Parameters.AddWithValue("@NextOwnerId", remaining[0].UserId);
            await promoteCmd.ExecuteNonQueryAsync();
        }

        var sysText = isSelfLeave
            ? $"{targetMember.DisplayName} 退出了群聊"
            : $"{user.DisplayName} 将 {targetMember.DisplayName} 移出了群聊";
        await InsertSystemMessageInTxAsync(connection, tx, conversationId, user.Id, sysText);
        await tx.CommitAsync();

        return affectedIds;
    }

    /// <summary>
    /// 批量移出群聊成员（仅群主或系统管理员可操作，自动保护群主与本人）
    /// </summary>
    public async Task<(IReadOnlyList<int> AffectedUserIds, IReadOnlyList<int> RemovedUserIds)> RemoveGroupMembersBatchAsync(
        CurrentUser user,
        int conversationId,
        IReadOnlyList<int> targetUserIds)
    {
        await using var connection = db.OpenConnection();
        var (convType, actorRole) = await EnsureMemberWithMetaAsync(connection, conversationId, user.Id);
        if (!string.Equals(convType, "group", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChatValidationException("私聊不支持移出成员。");
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        var members = (await LoadMembersLookupAsync(connection, [conversationId], onlineIds)).GetValueOrDefault(conversationId) ?? [];
        var owner = members.FirstOrDefault(m => m.Role == "owner");
        var validatedIds = ChatRules.ValidateBatchRemoveTargets(user.Id, actorRole, user.IsAdmin, owner?.UserId, targetUserIds);
        var toRemove = members.Where(m => validatedIds.Contains(m.UserId)).ToList();
        if (toRemove.Count == 0)
        {
            throw new ChatValidationException("所选成员不在当前群聊中。");
        }

        var affectedIds = members.Select(m => m.UserId).Distinct().ToList();
        var removedIds = toRemove.Select(m => m.UserId).ToList();
        var idParams = string.Join(", ", removedIds.Select((_, idx) => $"@R{idx}"));

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var delCmd = connection.CreateCommand())
        {
            delCmd.Transaction = tx;
            delCmd.CommandText = $"""
DELETE FROM ChatMessageMentions WHERE ConversationId = @ConvId AND MentionedUserId IN ({idParams});
DELETE FROM ChatMembers WHERE ConversationId = @ConvId AND UserId IN ({idParams});
""";
            delCmd.Parameters.AddWithValue("@ConvId", conversationId);
            for (var i = 0; i < removedIds.Count; i++)
            {
                delCmd.Parameters.AddWithValue($"@R{i}", removedIds[i]);
            }

            await delCmd.ExecuteNonQueryAsync();
        }

        var removedNames = string.Join("、", toRemove.Select(m => m.DisplayName));
        await InsertSystemMessageInTxAsync(connection, tx, conversationId, user.Id, $"{user.DisplayName} 将 {removedNames} 移出了群聊");
        await tx.CommitAsync();

        return (affectedIds, removedIds);
    }

    /// <summary>
    /// 主动转让群主给群内其他成员（仅当前群主或系统管理员可操作）
    /// </summary>
    public async Task<IReadOnlyList<int>> TransferGroupOwnerAsync(CurrentUser user, int conversationId, int newOwnerUserId)
    {
        if (newOwnerUserId <= 0)
        {
            throw new ChatValidationException("请选择有效的新群主。");
        }

        await using var connection = db.OpenConnection();
        var (convType, actorRole) = await EnsureMemberWithMetaAsync(connection, conversationId, user.Id);
        if (!string.Equals(convType, "group", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChatValidationException("仅群聊支持转让群主。");
        }

        if (actorRole != "owner" && !user.IsAdmin)
        {
            throw new ChatValidationException("仅群主或系统管理员可以转让群主。");
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        var members = (await LoadMembersLookupAsync(connection, [conversationId], onlineIds)).GetValueOrDefault(conversationId) ?? [];
        var target = members.FirstOrDefault(m => m.UserId == newOwnerUserId)
            ?? throw new ChatValidationException("目标成员不在当前群聊中。");

        if (target.Role == "owner")
        {
            return members.Select(m => m.UserId).ToList();
        }

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.Transaction = tx;
            updateCmd.CommandText = """
UPDATE ChatMembers SET MemberRole = N'member' WHERE ConversationId = @ConvId AND MemberRole = N'owner';
UPDATE ChatMembers SET MemberRole = N'owner' WHERE ConversationId = @ConvId AND UserId = @NewOwnerId;
""";
            updateCmd.Parameters.AddWithValue("@ConvId", conversationId);
            updateCmd.Parameters.AddWithValue("@NewOwnerId", newOwnerUserId);
            await updateCmd.ExecuteNonQueryAsync();
        }

        await InsertSystemMessageInTxAsync(connection, tx, conversationId, user.Id, $"{user.DisplayName} 已将群主转让给 {target.DisplayName}");
        await tx.CommitAsync();

        return members.Select(m => m.UserId).ToList();
    }

    /// <summary>
    /// 解散群聊（仅群主或系统管理员可操作）
    /// </summary>
    public async Task<(IReadOnlyList<int> AffectedUserIds, string GroupTitle)> DissolveGroupAsync(CurrentUser user, int conversationId)
    {
        await using var connection = db.OpenConnection();
        var (convType, actorRole) = await EnsureMemberWithMetaAsync(connection, conversationId, user.Id);
        if (!string.Equals(convType, "group", StringComparison.OrdinalIgnoreCase))
        {
            throw new ChatValidationException("仅群聊支持解散操作。");
        }

        if (actorRole != "owner" && !user.IsAdmin)
        {
            throw new ChatValidationException("仅群主或系统管理员可以解散群聊。");
        }

        string groupTitle = "群聊";
        await using (var titleCmd = connection.CreateCommand())
        {
            titleCmd.CommandText = "SELECT Title FROM ChatConversations WHERE Id = @ConvId;";
            titleCmd.Parameters.AddWithValue("@ConvId", conversationId);
            var raw = await titleCmd.ExecuteScalarAsync();
            if (raw is string s && !string.IsNullOrWhiteSpace(s))
            {
                groupTitle = s;
            }
        }

        var affectedIds = await LoadMemberIdsAsync(connection, conversationId);
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        await DeleteEntireConversationInTxAsync(connection, tx, conversationId);
        await tx.CommitAsync();

        return (affectedIds, groupTitle);
    }

    /// <summary>
    /// 拉取会话消息（支持 beforeId 向上翻页、afterId 增量补拉、aroundId 跨页/引用/@定位上下文加载，并过滤本人已删消息）
    /// </summary>
    public async Task<IReadOnlyList<ChatMessageView>> GetMessagesAsync(
        CurrentUser user,
        int conversationId,
        long? beforeId = null,
        long? afterId = null,
        long? aroundId = null,
        int take = 40)
    {
        var safeTake = Math.Clamp(take, 1, 100);
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);

        List<RawMessageRow> rows;
        if (aroundId.HasValue && aroundId.Value > 0)
        {
            var beforeTake = (safeTake / 2) + 1;
            var afterTake = Math.Max(1, safeTake - beforeTake);
            var firstHalf = await QueryMessageRowsAsync(connection, conversationId, user.Id, """
SELECT TOP (@Take)
       m.Id, m.ConversationId, m.SenderId, u.DisplayName, u.UserName, ISNULL(u.AvatarHue, 204),
       m.MessageType, m.Content, m.CodeContent, m.CodeLanguage, m.ReplyToMessageId, m.IsRecalled, m.CreatedAt, m.ForwardBundleId
FROM ChatMessages m
JOIN Users u ON u.Id = m.SenderId
WHERE m.ConversationId = @ConvId
  AND m.Id <= @CursorId
  AND NOT EXISTS (SELECT 1 FROM ChatMessageDeletions d WHERE d.MessageId = m.Id AND d.UserId = @UserId)
ORDER BY m.Id DESC;
""", beforeTake, aroundId.Value);
            firstHalf.Reverse();

            var secondHalf = await QueryMessageRowsAsync(connection, conversationId, user.Id, """
SELECT TOP (@Take)
       m.Id, m.ConversationId, m.SenderId, u.DisplayName, u.UserName, ISNULL(u.AvatarHue, 204),
       m.MessageType, m.Content, m.CodeContent, m.CodeLanguage, m.ReplyToMessageId, m.IsRecalled, m.CreatedAt, m.ForwardBundleId
FROM ChatMessages m
JOIN Users u ON u.Id = m.SenderId
WHERE m.ConversationId = @ConvId
  AND m.Id > @CursorId
  AND NOT EXISTS (SELECT 1 FROM ChatMessageDeletions d WHERE d.MessageId = m.Id AND d.UserId = @UserId)
ORDER BY m.Id ASC;
""", afterTake, aroundId.Value);

            rows = [.. firstHalf, .. secondHalf];
        }
        else if (afterId.HasValue)
        {
            rows = await QueryMessageRowsAsync(connection, conversationId, user.Id, """
SELECT TOP (@Take)
       m.Id, m.ConversationId, m.SenderId, u.DisplayName, u.UserName, ISNULL(u.AvatarHue, 204),
       m.MessageType, m.Content, m.CodeContent, m.CodeLanguage, m.ReplyToMessageId, m.IsRecalled, m.CreatedAt, m.ForwardBundleId
FROM ChatMessages m
JOIN Users u ON u.Id = m.SenderId
WHERE m.ConversationId = @ConvId
  AND m.Id > @CursorId
  AND NOT EXISTS (SELECT 1 FROM ChatMessageDeletions d WHERE d.MessageId = m.Id AND d.UserId = @UserId)
ORDER BY m.Id ASC;
""", safeTake, afterId.Value);
        }
        else
        {
            rows = await QueryMessageRowsAsync(connection, conversationId, user.Id, """
SELECT TOP (@Take)
       m.Id, m.ConversationId, m.SenderId, u.DisplayName, u.UserName, ISNULL(u.AvatarHue, 204),
       m.MessageType, m.Content, m.CodeContent, m.CodeLanguage, m.ReplyToMessageId, m.IsRecalled, m.CreatedAt, m.ForwardBundleId
FROM ChatMessages m
JOIN Users u ON u.Id = m.SenderId
WHERE m.ConversationId = @ConvId
  AND (@CursorId IS NULL OR m.Id < @CursorId)
  AND NOT EXISTS (SELECT 1 FROM ChatMessageDeletions d WHERE d.MessageId = m.Id AND d.UserId = @UserId)
ORDER BY m.Id DESC;
""", safeTake, beforeId);
            rows.Reverse();
        }

        return await HydrateMessagesAsync(connection, conversationId, user.Id, rows);
    }

    /// <summary>
    /// 搜索当前用户参与会话中的消息正文、代码与附件名称（排除本人已删除与已撤回消息）
    /// </summary>
    public async Task<IReadOnlyList<ChatSearchHit>> SearchMessagesAsync(
        CurrentUser user,
        string? query,
        int? conversationId = null,
        int take = 40)
    {
        var keyword = (query ?? "").Trim();
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return [];
        }

        var safeTake = Math.Clamp(take, 1, 80);
        await using var connection = db.OpenConnection();
        if (conversationId.HasValue)
        {
            await EnsureMemberAsync(connection, conversationId.Value, user.Id);
        }

        var escaped = keyword.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
        var likePattern = $"%{escaped}%";

        var hits = new List<ChatSearchHit>();
        var convIds = new HashSet<int>();
        var rawRows = new List<(int ConvId, string ConvType, string? ConvTitle, long MsgId, int SenderId, string SenderName, string MsgType, string Content, string? CodeContent, string? CodeLang, int ImgCnt, int FileCnt, string? FirstFileName, DateTime CreatedAt)>();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
SELECT TOP (@Take)
       c.Id, c.ConversationType, c.Title,
       m.Id, m.SenderId, u.DisplayName, m.MessageType, m.Content, m.CodeContent, m.CodeLanguage,
       (SELECT COUNT(1) FROM ChatAttachments a1 WHERE a1.MessageId = m.Id AND a1.DisplayKind = N'image') AS ImgCnt,
       (SELECT COUNT(1) FROM ChatAttachments a2 WHERE a2.MessageId = m.Id AND a2.DisplayKind <> N'image') AS FileCnt,
       (SELECT TOP 1 a3.FileName FROM ChatAttachments a3 WHERE a3.MessageId = m.Id AND a3.DisplayKind <> N'image' ORDER BY a3.SortOrder, a3.Id) AS FirstFileName,
       m.CreatedAt
FROM ChatMessages m
JOIN ChatConversations c ON c.Id = m.ConversationId
JOIN ChatMembers cm ON cm.ConversationId = c.Id AND cm.UserId = @UserId
JOIN Users u ON u.Id = m.SenderId
WHERE m.IsRecalled = 0
  AND m.MessageType <> N'system'
  AND (@ConvId IS NULL OR c.Id = @ConvId)
  AND NOT EXISTS (
      SELECT 1 FROM ChatMessageDeletions d
      WHERE d.MessageId = m.Id AND d.UserId = @UserId
  )
  AND (
      m.Content LIKE @LikePattern
      OR m.CodeContent LIKE @LikePattern
      OR EXISTS (
          SELECT 1 FROM ChatAttachments a
          WHERE a.MessageId = m.Id AND a.FileName LIKE @LikePattern
      )
      OR EXISTS (
          SELECT 1 FROM ChatForwardBundles fb
          WHERE fb.Id = m.ForwardBundleId
            AND (fb.Title LIKE @LikePattern OR fb.PreviewLinesJson LIKE @LikePattern)
      )
  )
ORDER BY m.Id DESC;
""";
            command.Parameters.AddWithValue("@Take", safeTake);
            command.Parameters.AddWithValue("@UserId", user.Id);
            command.Parameters.AddWithValue("@ConvId", conversationId.HasValue ? conversationId.Value : DBNull.Value);
            command.Parameters.AddWithValue("@LikePattern", likePattern);

            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var cId = reader.GetInt32(0);
                convIds.Add(cId);
                rawRows.Add((
                    cId,
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetInt64(3),
                    reader.GetInt32(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.GetInt32(10),
                    reader.GetInt32(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12),
                    DateTime.SpecifyKind(reader.GetDateTime(13), DateTimeKind.Utc)));
            }
        }

        if (rawRows.Count == 0)
        {
            return [];
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        var membersByConv = await LoadMembersLookupAsync(connection, convIds.ToList(), onlineIds);

        foreach (var row in rawRows)
        {
            string convTitle;
            if (string.Equals(row.ConvType, "direct", StringComparison.OrdinalIgnoreCase))
            {
                var peer = membersByConv.GetValueOrDefault(row.ConvId)?.FirstOrDefault(m => m.UserId != user.Id);
                convTitle = peer?.DisplayName ?? "私聊会话";
            }
            else
            {
                convTitle = string.IsNullOrWhiteSpace(row.ConvTitle) ? "群聊会话" : row.ConvTitle!;
            }

            var snippet = ChatRules.BuildRichPreviewText(row.MsgType, row.Content, false, row.CodeContent, row.CodeLang, row.ImgCnt, row.FileCnt, row.FirstFileName);
            hits.Add(new ChatSearchHit(row.ConvId, convTitle, row.ConvType, row.MsgId, row.SenderId, row.SenderName, row.MsgType, snippet, row.CreatedAt));
        }

        return hits;
    }

    /// <summary>
    /// 发送聊天消息（支持纯文本、多图、多文件、CodeMirror 代码块及图文码任意组合混排，支持引用回复与 @ 成员提醒）
    /// </summary>
    public async Task<ChatSendResult> SendMessageAsync(
        CurrentUser user,
        int conversationId,
        string? messageType,
        string? content,
        string? codeContent,
        string? codeLanguage,
        long? replyToMessageId,
        string? uploadId,
        IReadOnlyList<string>? imageUploadIds,
        IReadOnlyList<string>? fileUploadIds,
        IReadOnlyList<int>? mentionedUserIds,
        bool isMentionAll,
        CancellationToken cancellationToken = default)
    {
        var requestedType = ChatRules.NormalizeMessageType(messageType);
        var rawText = (content ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var rawCode = (codeContent ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

        // 向下兼容旧版单代码块发送契约（messageType = "code" 且代码在 content 中）
        if (requestedType == "code" && string.IsNullOrWhiteSpace(rawCode) && !string.IsNullOrWhiteSpace(rawText))
        {
            rawCode = rawText;
            rawText = "";
        }

        // 向下兼容旧版单附件 uploadId 契约
        var imgIds = (imageUploadIds ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        var fIds = (fileUploadIds ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (!string.IsNullOrWhiteSpace(uploadId))
        {
            if (requestedType == "image" && !imgIds.Contains(uploadId))
            {
                imgIds.Add(uploadId);
            }
            else if (requestedType != "image" && !fIds.Contains(uploadId))
            {
                fIds.Add(uploadId);
            }
        }

        // 若单附件兼容路径把文件名塞在 content 里且并无用户附加文本，清空默认文件名文本以免气泡多余一行文件名
        if (!string.IsNullOrWhiteSpace(uploadId) && (requestedType is "image" or "file") && imgIds.Count + fIds.Count == 1 && imageUploadIds is null && fileUploadIds is null)
        {
            rawText = "";
        }

        var normalizedText = rawText.Trim();
        var hasText = !string.IsNullOrWhiteSpace(normalizedText);
        var hasCode = !string.IsNullOrWhiteSpace(rawCode);
        var hasImages = imgIds.Count > 0;
        var hasFiles = fIds.Count > 0;

        if (!hasText && !hasCode && !hasImages && !hasFiles)
        {
            throw new ChatValidationException("消息内容不能为空。");
        }

        if (normalizedText.Length > MaxMessageLength)
        {
            throw new ChatValidationException($"单条消息文字长度不能超过 {MaxMessageLength} 个字符。");
        }

        if (rawCode.Length > MaxCodeLength)
        {
            throw new ChatValidationException($"代码块长度不能超过 {MaxCodeLength} 个字符。");
        }

        string? normalizedLang = hasCode ? SourceFilePolicy.NormalizeLanguage(codeLanguage) : null;
        string? savedCode = hasCode ? rawCode : null;

        var kindCount = (hasText ? 1 : 0) + (hasCode ? 1 : 0) + (hasImages ? 1 : 0) + (hasFiles ? 1 : 0);
        var finalType = kindCount > 1 || imgIds.Count > 1 || fIds.Count > 1
            ? "mixed"
            : hasCode ? "code"
            : hasImages ? "image"
            : hasFiles ? "file"
            : "text";

        await using var connection = db.OpenConnection();
        var (convType, _) = await EnsureMemberWithMetaAsync(connection, conversationId, user.Id);
        var isGroup = string.Equals(convType, "group", StringComparison.OrdinalIgnoreCase);

        if (replyToMessageId.HasValue)
        {
            await using var checkReply = connection.CreateCommand();
            checkReply.CommandText = "SELECT COUNT(1) FROM ChatMessages WHERE Id = @ReplyId AND ConversationId = @ConvId;";
            checkReply.Parameters.AddWithValue("@ReplyId", replyToMessageId.Value);
            checkReply.Parameters.AddWithValue("@ConvId", conversationId);
            if (Convert.ToInt32(await checkReply.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                replyToMessageId = null;
            }
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        var members = (await LoadMembersLookupAsync(connection, [conversationId], onlineIds)).GetValueOrDefault(conversationId) ?? [];
        var mentionTuples = members.Select(m => (m.UserId, m.DisplayName, m.UserName)).ToList();
        var mentionResolution = ChatRules.ResolveMentionTargets(
            normalizedText,
            mentionedUserIds,
            isMentionAll,
            isGroup,
            user.Id,
            mentionTuples);

        var consumedAttachments = (hasImages || hasFiles)
            ? await chunkUploads.ConsumeChatAttachmentsAsync(imgIds, fIds, user, cancellationToken)
            : [];

        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        long messageId;
        DateTime createdAt;

        await using (var insertMsg = connection.CreateCommand())
        {
            insertMsg.Transaction = tx;
            insertMsg.CommandText = """
INSERT INTO ChatMessages(ConversationId, SenderId, MessageType, Content, CodeContent, CodeLanguage, ReplyToMessageId)
OUTPUT INSERTED.Id, INSERTED.CreatedAt
VALUES(@ConvId, @SenderId, @MessageType, @Content, @CodeContent, @CodeLanguage, @ReplyToId);
""";
            insertMsg.Parameters.AddWithValue("@ConvId", conversationId);
            insertMsg.Parameters.AddWithValue("@SenderId", user.Id);
            insertMsg.Parameters.AddWithValue("@MessageType", finalType);
            insertMsg.Parameters.AddWithValue("@Content", normalizedText);
            insertMsg.Parameters.AddWithValue("@CodeContent", savedCode is null ? DBNull.Value : savedCode);
            insertMsg.Parameters.AddWithValue("@CodeLanguage", normalizedLang is null ? DBNull.Value : normalizedLang);
            insertMsg.Parameters.AddWithValue("@ReplyToId", replyToMessageId.HasValue ? replyToMessageId.Value : DBNull.Value);

            await using var reader = await insertMsg.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            messageId = reader.GetInt64(0);
            createdAt = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
        }

        for (var idx = 0; idx < consumedAttachments.Count; idx++)
        {
            var att = consumedAttachments[idx];
            await using var insertAtt = connection.CreateCommand();
            insertAtt.Transaction = tx;
            insertAtt.CommandText = """
INSERT INTO ChatAttachments(MessageId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder)
VALUES(@MessageId, @FileName, @StoredPath, @ContentType, @FileSize, @DisplayKind, @SortOrder);
""";
            insertAtt.Parameters.AddWithValue("@MessageId", messageId);
            insertAtt.Parameters.AddWithValue("@FileName", att.FileName);
            insertAtt.Parameters.AddWithValue("@StoredPath", att.StoredPath);
            insertAtt.Parameters.AddWithValue("@ContentType", att.ContentType);
            insertAtt.Parameters.AddWithValue("@FileSize", att.FileSize);
            insertAtt.Parameters.AddWithValue("@DisplayKind", att.DisplayKind);
            insertAtt.Parameters.AddWithValue("@SortOrder", idx);
            await insertAtt.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var targetUserId in mentionResolution.MentionedUserIds)
        {
            await using var insertMention = connection.CreateCommand();
            insertMention.Transaction = tx;
            insertMention.CommandText = """
INSERT INTO ChatMessageMentions(ConversationId, MessageId, MentionedUserId, IsMentionAll, IsRead)
VALUES(@ConvId, @MsgId, @TargetUserId, @IsAll, 0);
""";
            insertMention.Parameters.AddWithValue("@ConvId", conversationId);
            insertMention.Parameters.AddWithValue("@MsgId", messageId);
            insertMention.Parameters.AddWithValue("@TargetUserId", targetUserId);
            insertMention.Parameters.AddWithValue("@IsAll", mentionResolution.IsMentionAll);
            await insertMention.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var updateConv = connection.CreateCommand())
        {
            updateConv.Transaction = tx;
            updateConv.CommandText = """
UPDATE ChatConversations
SET LastMessageId = @MsgId, LastMessageAt = @CreatedAt
WHERE Id = @ConvId;

UPDATE ChatMembers
SET HiddenAt = NULL,
    ManualUnread = CASE WHEN UserId = @SenderId THEN 0 ELSE ManualUnread END,
    LastReadMessageId = CASE WHEN UserId = @SenderId AND LastReadMessageId < @MsgId THEN @MsgId ELSE LastReadMessageId END
WHERE ConversationId = @ConvId;
""";
            updateConv.Parameters.AddWithValue("@MsgId", messageId);
            updateConv.Parameters.AddWithValue("@CreatedAt", createdAt);
            updateConv.Parameters.AddWithValue("@ConvId", conversationId);
            updateConv.Parameters.AddWithValue("@SenderId", user.Id);
            await updateConv.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);

        var memberIds = members.Select(m => m.UserId).ToList();
        var hydrated = await HydrateMessagesAsync(connection, conversationId, user.Id, [
            new RawMessageRow(messageId, conversationId, user.Id, user.DisplayName, user.UserName, user.AvatarHue, finalType, normalizedText, savedCode, normalizedLang, replyToMessageId, false, createdAt)
        ]);

        ChatMentionAlert? mentionAlert = null;
        if (mentionResolution.MentionedUserIds.Count > 0)
        {
            string convTitle;
            if (isGroup)
            {
                await using var titleCmd = connection.CreateCommand();
                titleCmd.CommandText = "SELECT Title FROM ChatConversations WHERE Id = @ConvId;";
                titleCmd.Parameters.AddWithValue("@ConvId", conversationId);
                convTitle = (await titleCmd.ExecuteScalarAsync(cancellationToken) as string) ?? "群聊会话";
            }
            else
            {
                convTitle = user.DisplayName;
            }

            var imgCount = consumedAttachments.Count(a => a.DisplayKind == "image");
            var fileCount = consumedAttachments.Count - imgCount;
            var firstFile = consumedAttachments.FirstOrDefault(a => a.DisplayKind != "image")?.FileName;
            var preview = ChatRules.BuildRichPreviewText(finalType, normalizedText, false, savedCode, normalizedLang, imgCount, fileCount, firstFile);
            mentionAlert = new ChatMentionAlert(
                conversationId,
                convTitle,
                convType,
                messageId,
                user.Id,
                user.DisplayName,
                preview,
                mentionResolution.IsMentionAll);
        }

        return new ChatSendResult(hydrated[0], memberIds, mentionResolution.MentionedUserIds, mentionAlert);
    }

    /// <summary>
    /// 推进当前用户在指定会话中的已读游标，并清除手动未读标记（右键“标为已读”时可同时清除未读 @）
    /// </summary>
    public async Task<ChatReadReceipt> MarkReadAsync(CurrentUser user, int conversationId, long? upToMessageId = null, bool clearMentions = false)
    {
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);

        long targetId;
        if (upToMessageId.HasValue && upToMessageId.Value > 0)
        {
            targetId = upToMessageId.Value;
        }
        else
        {
            await using var maxCmd = connection.CreateCommand();
            maxCmd.CommandText = "SELECT ISNULL(MAX(Id), 0) FROM ChatMessages WHERE ConversationId = @ConvId;";
            maxCmd.Parameters.AddWithValue("@ConvId", conversationId);
            targetId = Convert.ToInt64(await maxCmd.ExecuteScalarAsync());
        }

        long currentRead;
        await using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.CommandText = """
UPDATE ChatMembers
SET LastReadMessageId = CASE WHEN LastReadMessageId < @TargetId THEN @TargetId ELSE LastReadMessageId END,
    ManualUnread = 0
OUTPUT INSERTED.LastReadMessageId
WHERE ConversationId = @ConvId AND UserId = @UserId;
""";
            updateCmd.Parameters.AddWithValue("@TargetId", targetId);
            updateCmd.Parameters.AddWithValue("@ConvId", conversationId);
            updateCmd.Parameters.AddWithValue("@UserId", user.Id);
            currentRead = Convert.ToInt64(await updateCmd.ExecuteScalarAsync());
        }

        if (clearMentions)
        {
            await MarkMentionsReadInternalAsync(connection, user.Id, conversationId, null);
        }

        var memberIds = await LoadMemberIdsAsync(connection, conversationId);
        return new ChatReadReceipt(conversationId, user.Id, currentRead, memberIds);
    }

    /// <summary>
    /// 标记当前用户在会话中的指定单条或全部 @ 提醒为已读
    /// </summary>
    public async Task MarkMentionsReadAsync(CurrentUser user, int conversationId, long? messageId = null)
    {
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);
        await MarkMentionsReadInternalAsync(connection, user.Id, conversationId, messageId);
    }

    /// <summary>
    /// 手动将会话标记为未读（或取消手动未读）
    /// </summary>
    public async Task SetManualUnreadAsync(CurrentUser user, int conversationId, bool manualUnread)
    {
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE ChatMembers SET ManualUnread = @Val WHERE ConversationId = @ConvId AND UserId = @UserId;";
        cmd.Parameters.AddWithValue("@Val", manualUnread);
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@UserId", user.Id);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// 设置或取消会话置顶
    /// </summary>
    public async Task SetPinnedAsync(CurrentUser user, int conversationId, bool isPinned)
    {
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
UPDATE ChatMembers
SET IsPinned = @Pin,
    PinnedAt = CASE WHEN @Pin = 1 THEN SYSUTCDATETIME() ELSE NULL END
WHERE ConversationId = @ConvId AND UserId = @UserId;
""";
        cmd.Parameters.AddWithValue("@Pin", isPinned);
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@UserId", user.Id);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// 设置或取消会话消息免打扰
    /// </summary>
    public async Task SetMutedAsync(CurrentUser user, int conversationId, bool isMuted)
    {
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE ChatMembers SET IsMuted = @Mute WHERE ConversationId = @ConvId AND UserId = @UserId;";
        cmd.Parameters.AddWithValue("@Mute", isMuted);
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@UserId", user.Id);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// 从当前用户会话列表中隐藏会话（不退群、不删历史，有新消息或重新私聊时自动恢复）
    /// </summary>
    public async Task HideConversationAsync(CurrentUser user, int conversationId)
    {
        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
DECLARE @MaxMsgId bigint = ISNULL((SELECT MAX(Id) FROM ChatMessages WHERE ConversationId = @ConvId), 0);
UPDATE ChatMembers
SET HiddenAt = SYSUTCDATETIME(),
    ManualUnread = 0,
    LastReadMessageId = CASE WHEN LastReadMessageId < @MaxMsgId THEN @MaxMsgId ELSE LastReadMessageId END
WHERE ConversationId = @ConvId AND UserId = @UserId;

UPDATE ChatMessageMentions
SET IsRead = 1
WHERE ConversationId = @ConvId AND MentionedUserId = @UserId AND IsRead = 0;
""";
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@UserId", user.Id);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// 撤回本人 2 分钟内发送的消息，并向调用方返回原文本供“重新编辑”使用
    /// </summary>
    public async Task<ChatRecallResult> RecallMessageAsync(CurrentUser user, long messageId)
    {
        await using var connection = db.OpenConnection();
        int conversationId;
        int senderId;
        string senderName;
        bool isRecalled;
        DateTime createdAt;
        string originalText;

        await using (var queryCmd = connection.CreateCommand())
        {
            queryCmd.CommandText = """
SELECT m.ConversationId, m.SenderId, u.DisplayName, m.IsRecalled, m.CreatedAt, m.MessageType, m.Content
FROM ChatMessages m
JOIN Users u ON u.Id = m.SenderId
WHERE m.Id = @MessageId;
""";
            queryCmd.Parameters.AddWithValue("@MessageId", messageId);
            await using var reader = await queryCmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                throw new ChatValidationException("消息不存在。");
            }

            conversationId = reader.GetInt32(0);
            senderId = reader.GetInt32(1);
            senderName = reader.GetString(2);
            isRecalled = reader.GetBoolean(3);
            createdAt = DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc);
            var msgType = reader.GetString(5);
            originalText = string.Equals(msgType, "forward", StringComparison.OrdinalIgnoreCase)
                ? ""
                : reader.GetString(6);
            if (msgType == "system")
            {
                throw new ChatValidationException("系统提示消息不支持撤回。");
            }
        }

        await EnsureMemberAsync(connection, conversationId, user.Id);

        if (!ChatRules.CanRecall(senderId, user.Id, isRecalled, createdAt, DateTime.UtcNow))
        {
            throw new ChatValidationException(isRecalled ? "该消息已撤回。" : "仅支持撤回自己 2 分钟内发送的消息。");
        }

        await using (var updateCmd = connection.CreateCommand())
        {
            updateCmd.CommandText = """
UPDATE ChatMessages
SET IsRecalled = 1, RecalledAt = SYSUTCDATETIME(), Content = N'', CodeContent = NULL
WHERE Id = @MessageId AND SenderId = @SenderId AND IsRecalled = 0;

UPDATE ChatMessageMentions
SET IsRead = 1
WHERE MessageId = @MessageId AND IsRead = 0;
""";
            updateCmd.Parameters.AddWithValue("@MessageId", messageId);
            updateCmd.Parameters.AddWithValue("@SenderId", user.Id);
            await updateCmd.ExecuteNonQueryAsync();
        }

        var memberIds = await LoadMemberIdsAsync(connection, conversationId);
        return new ChatRecallResult(
            conversationId,
            messageId,
            senderId,
            senderName,
            string.IsNullOrWhiteSpace(originalText) ? null : originalText,
            memberIds);
    }

    /// <summary>
    /// 单向删除聊天消息（仅对当前用户隐藏，不影响他人）
    /// </summary>
    public async Task<int> DeleteMessageForUserAsync(CurrentUser user, long messageId)
    {
        await using var connection = db.OpenConnection();
        int conversationId;
        await using (var queryCmd = connection.CreateCommand())
        {
            queryCmd.CommandText = "SELECT ConversationId FROM ChatMessages WHERE Id = @MsgId;";
            queryCmd.Parameters.AddWithValue("@MsgId", messageId);
            var raw = await queryCmd.ExecuteScalarAsync();
            if (raw is null || raw == DBNull.Value)
            {
                throw new ChatValidationException("消息不存在。");
            }

            conversationId = Convert.ToInt32(raw);
        }

        await EnsureMemberAsync(connection, conversationId, user.Id);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
IF NOT EXISTS (SELECT 1 FROM ChatMessageDeletions WHERE MessageId = @MsgId AND UserId = @UserId)
    INSERT INTO ChatMessageDeletions(MessageId, UserId) VALUES(@MsgId, @UserId);

UPDATE ChatMessageMentions
SET IsRead = 1
WHERE MessageId = @MsgId AND MentionedUserId = @UserId AND IsRead = 0;
""";
        cmd.Parameters.AddWithValue("@MsgId", messageId);
        cmd.Parameters.AddWithValue("@UserId", user.Id);
        await cmd.ExecuteNonQueryAsync();

        return conversationId;
    }

    /// <summary>
    /// 批量单向删除会话消息（仅从当前用户视图隐藏，单次最多 50 条）
    /// </summary>
    public async Task<int> DeleteMessagesBatchForUserAsync(CurrentUser user, int conversationId, IReadOnlyList<long> messageIds)
    {
        var ids = (messageIds ?? []).Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0)
        {
            throw new ChatValidationException("请至少选择 1 条要删除的消息。");
        }

        if (ids.Count > ChatRules.MaxForwardMessages)
        {
            throw new ChatValidationException($"单次最多批量删除 {ChatRules.MaxForwardMessages} 条消息。");
        }

        await using var connection = db.OpenConnection();
        await EnsureMemberAsync(connection, conversationId, user.Id);

        var idParams = string.Join(", ", ids.Select((_, i) => $"@DM{i}"));
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
INSERT INTO ChatMessageDeletions(MessageId, UserId)
SELECT m.Id, @UserId
FROM ChatMessages m
WHERE m.ConversationId = @ConvId
  AND m.Id IN ({idParams})
  AND NOT EXISTS (
      SELECT 1 FROM ChatMessageDeletions d
      WHERE d.MessageId = m.Id AND d.UserId = @UserId
  );

UPDATE ChatMessageMentions
SET IsRead = 1
WHERE ConversationId = @ConvId
  AND MentionedUserId = @UserId
  AND MessageId IN ({idParams})
  AND IsRead = 0;
""";
        cmd.Parameters.AddWithValue("@UserId", user.Id);
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        for (var i = 0; i < ids.Count; i++)
        {
            cmd.Parameters.AddWithValue($"@DM{i}", ids[i]);
        }

        var affected = await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return affected;
    }

    /// <summary>
    /// 多选或单条转发消息（支持合并转发生成独立快照与嵌套聊天记录、逐条原样转发、多目标同时发送及选填附带留言）
    /// </summary>
    public async Task<IReadOnlyList<ChatForwardTargetResult>> ForwardMessagesAsync(
        CurrentUser user,
        int sourceConversationId,
        IReadOnlyList<long> messageIds,
        string? rawMode,
        IReadOnlyList<int>? targetConversationIds,
        IReadOnlyList<int>? targetUserIds,
        string? comment,
        CancellationToken cancellationToken = default)
    {
        var requestedMsgIds = (messageIds ?? []).Where(id => id > 0).Distinct().ToList();
        if (requestedMsgIds.Count == 0)
        {
            throw new ChatValidationException("请选择要转发的消息。");
        }

        if (requestedMsgIds.Count > ChatRules.MaxForwardMessages)
        {
            throw new ChatValidationException($"单次最多选择 {ChatRules.MaxForwardMessages} 条消息进行转发。");
        }

        // 先将勾选的联系人解析/创建为私聊会话，并与已选会话 ID 合并去重
        var resolvedTargetConvIds = new List<int>();
        foreach (var convId in (targetConversationIds ?? []).Where(id => id > 0))
        {
            if (!resolvedTargetConvIds.Contains(convId))
            {
                resolvedTargetConvIds.Add(convId);
            }
        }

        foreach (var targetUid in (targetUserIds ?? []).Where(id => id > 0 && id != user.Id).Distinct())
        {
            var directConv = await EnsureDirectConversationAsync(user, targetUid);
            if (!resolvedTargetConvIds.Contains(directConv.Id))
            {
                resolvedTargetConvIds.Add(directConv.Id);
            }
        }

        await using var connection = db.OpenConnection();
        var (srcConvType, _) = await EnsureMemberWithMetaAsync(connection, sourceConversationId, user.Id);

        foreach (var targetConvId in resolvedTargetConvIds)
        {
            await EnsureMemberAsync(connection, targetConvId, user.Id);
        }

        // 拉取源会话标题与成员姓名（用于生成「XXX的聊天记录」标题）
        string? srcConvTitle = null;
        await using (var srcTitleCmd = connection.CreateCommand())
        {
            srcTitleCmd.CommandText = "SELECT Title FROM ChatConversations WHERE Id = @ConvId;";
            srcTitleCmd.Parameters.AddWithValue("@ConvId", sourceConversationId);
            srcConvTitle = await srcTitleCmd.ExecuteScalarAsync(cancellationToken) as string;
        }

        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        var srcMembers = (await LoadMembersLookupAsync(connection, [sourceConversationId], onlineIds)).GetValueOrDefault(sourceConversationId) ?? [];
        var participantNames = srcMembers.Select(m => m.DisplayName).ToList();

        // 按时间正序（Id ASC）拉取有效源消息（过滤系统消息、已撤回消息、跨会话伪造 ID 及本人已删消息）
        var msgParams = string.Join(", ", requestedMsgIds.Select((_, idx) => $"@FM{idx}"));
        var sourceRows = new List<RawMessageRow>();
        await using (var srcMsgCmd = connection.CreateCommand())
        {
            srcMsgCmd.CommandText = $"""
SELECT m.Id, m.ConversationId, m.SenderId, u.DisplayName, u.UserName, ISNULL(u.AvatarHue, 204),
       m.MessageType, m.Content, m.CodeContent, m.CodeLanguage, m.ReplyToMessageId, m.IsRecalled, m.CreatedAt, m.ForwardBundleId
FROM ChatMessages m
JOIN Users u ON u.Id = m.SenderId
WHERE m.ConversationId = @SrcConvId
  AND m.Id IN ({msgParams})
  AND m.IsRecalled = 0
  AND m.MessageType <> N'system'
  AND NOT EXISTS (
      SELECT 1 FROM ChatMessageDeletions d
      WHERE d.MessageId = m.Id AND d.UserId = @UserId
  )
ORDER BY m.Id ASC;
""";
            srcMsgCmd.Parameters.AddWithValue("@SrcConvId", sourceConversationId);
            srcMsgCmd.Parameters.AddWithValue("@UserId", user.Id);
            for (var i = 0; i < requestedMsgIds.Count; i++)
            {
                srcMsgCmd.Parameters.AddWithValue($"@FM{i}", requestedMsgIds[i]);
            }

            await using var reader = await srcMsgCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                sourceRows.Add(new RawMessageRow(
                    reader.GetInt64(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt32(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetInt64(10),
                    reader.GetBoolean(11),
                    DateTime.SpecifyKind(reader.GetDateTime(12), DateTimeKind.Utc),
                    reader.IsDBNull(13) ? null : reader.GetInt64(13)));
            }
        }

        // 查询源消息中已有合并转发合集的最大嵌套深度
        var srcBundleIds = sourceRows.Where(r => r.ForwardBundleId.HasValue).Select(r => r.ForwardBundleId!.Value).Distinct().ToList();
        var maxSourceBundleDepth = 0;
        var srcBundlePreviews = new Dictionary<long, ChatForwardPreview>();
        if (srcBundleIds.Count > 0)
        {
            srcBundlePreviews = await LoadForwardBundlesPreviewLookupAsync(connection, srcBundleIds);
            var bParams = string.Join(", ", srcBundleIds.Select((_, idx) => $"@BD{idx}"));
            await using var depthCmd = connection.CreateCommand();
            depthCmd.CommandText = $"SELECT ISNULL(MAX(Depth), 0) FROM ChatForwardBundles WHERE Id IN ({bParams});";
            for (var i = 0; i < srcBundleIds.Count; i++)
            {
                depthCmd.Parameters.AddWithValue($"@BD{i}", srcBundleIds[i]);
            }

            maxSourceBundleDepth = Convert.ToInt32(await depthCmd.ExecuteScalarAsync(cancellationToken));
        }

        var trimmedComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        var mode = ChatRules.ValidateAndNormalizeForwardMode(
            rawMode,
            sourceRows.Count,
            resolvedTargetConvIds.Count,
            maxSourceBundleDepth,
            trimmedComment);

        // 预加载所有源消息的原始附件元数据（包含磁盘 StoredPath 供零拷贝复用）
        var rawAttachmentsByMsg = await LoadRawAttachmentMetasAsync(connection, sourceRows.Select(r => r.Id).ToList(), cancellationToken);

        var bundleTitle = ChatRules.BuildForwardBundleTitle(srcConvType, srcConvTitle, participantNames);
        var previewTuples = sourceRows.Select(r =>
        {
            var atts = rawAttachmentsByMsg.GetValueOrDefault(r.Id) ?? [];
            var imgCnt = atts.Count(a => a.DisplayKind == "image");
            var fileCnt = atts.Count - imgCnt;
            var firstFile = atts.FirstOrDefault(a => a.DisplayKind != "image")?.FileName;
            var textForPreview = r.Type == "forward" && r.ForwardBundleId.HasValue && srcBundlePreviews.TryGetValue(r.ForwardBundleId.Value, out var bp)
                ? bp.Title
                : r.Content;
            var p = ChatRules.BuildRichPreviewText(r.Type, textForPreview, false, r.CodeContent, r.CodeLang, imgCnt, fileCnt, firstFile);
            return (r.SenderName, p);
        }).ToList();
        var previewLines = ChatRules.BuildForwardPreviewLines(previewTuples, 4);
        var previewLinesJson = JsonSerializer.Serialize(previewLines);

        var results = new List<ChatForwardTargetResult>(resolvedTargetConvIds.Count);
        foreach (var targetConvId in resolvedTargetConvIds)
        {
            var createdRawRows = new List<RawMessageRow>();
            await using (var tx = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken))
            {
                long lastInsertedMsgId = 0;
                DateTime lastInsertedAt = DateTime.UtcNow;

                if (mode == "merged")
                {
                    var (msgId, createdAt) = await InsertForwardedChatMessageInTxAsync(
                        connection, tx, targetConvId, user.Id, "forward", bundleTitle, null, null, cancellationToken);

                    long newBundleId;
                    await using (var bundleCmd = connection.CreateCommand())
                    {
                        bundleCmd.Transaction = tx;
                        bundleCmd.CommandText = """
INSERT INTO ChatForwardBundles(OwnerConversationId, OwnerMessageId, Title, PreviewLinesJson, ItemCount, Depth)
OUTPUT INSERTED.Id
VALUES(@OwnerConvId, @OwnerMsgId, @Title, @PreviewJson, @ItemCount, @Depth);
""";
                        bundleCmd.Parameters.AddWithValue("@OwnerConvId", targetConvId);
                        bundleCmd.Parameters.AddWithValue("@OwnerMsgId", msgId);
                        bundleCmd.Parameters.AddWithValue("@Title", bundleTitle);
                        bundleCmd.Parameters.AddWithValue("@PreviewJson", previewLinesJson);
                        bundleCmd.Parameters.AddWithValue("@ItemCount", sourceRows.Count);
                        bundleCmd.Parameters.AddWithValue("@Depth", maxSourceBundleDepth + 1);
                        newBundleId = Convert.ToInt64(await bundleCmd.ExecuteScalarAsync(cancellationToken));
                    }

                    await BindMessageForwardBundleInTxAsync(connection, tx, msgId, newBundleId, cancellationToken);

                    for (var idx = 0; idx < sourceRows.Count; idx++)
                    {
                        var src = sourceRows[idx];
                        long? nestedBundleId = null;
                        if (src.Type == "forward" && src.ForwardBundleId.HasValue)
                        {
                            nestedBundleId = await CloneForwardBundleTreeInTxAsync(
                                connection, tx, src.ForwardBundleId.Value, targetConvId, msgId, cancellationToken);
                        }

                        var effectiveCode = (src.Type == "code" && string.IsNullOrEmpty(src.CodeContent)) ? src.Content : src.CodeContent;
                        var effectiveText = (src.Type == "code" && string.IsNullOrEmpty(src.CodeContent)) ? "" : src.Content;

                        long itemId;
                        await using (var itemCmd = connection.CreateCommand())
                        {
                            itemCmd.Transaction = tx;
                            itemCmd.CommandText = """
INSERT INTO ChatForwardItems(BundleId, SortOrder, OriginalSenderId, SenderName, SenderUserName, SenderAvatarHue, MessageType, Content, CodeContent, CodeLanguage, NestedBundleId, OriginalCreatedAt)
OUTPUT INSERTED.Id
VALUES(@BundleId, @SortOrder, @OrigSenderId, @SenderName, @SenderUserName, @Hue, @MsgType, @Content, @CodeContent, @CodeLang, @NestedId, @OrigAt);
""";
                            itemCmd.Parameters.AddWithValue("@BundleId", newBundleId);
                            itemCmd.Parameters.AddWithValue("@SortOrder", idx);
                            itemCmd.Parameters.AddWithValue("@OrigSenderId", src.SenderId);
                            itemCmd.Parameters.AddWithValue("@SenderName", src.SenderName);
                            itemCmd.Parameters.AddWithValue("@SenderUserName", src.SenderUserName);
                            itemCmd.Parameters.AddWithValue("@Hue", src.SenderHue);
                            itemCmd.Parameters.AddWithValue("@MsgType", src.Type);
                            itemCmd.Parameters.AddWithValue("@Content", effectiveText);
                            itemCmd.Parameters.AddWithValue("@CodeContent", string.IsNullOrEmpty(effectiveCode) ? DBNull.Value : effectiveCode);
                            itemCmd.Parameters.AddWithValue("@CodeLang", string.IsNullOrEmpty(src.CodeLang) ? DBNull.Value : src.CodeLang);
                            itemCmd.Parameters.AddWithValue("@NestedId", nestedBundleId.HasValue ? nestedBundleId.Value : DBNull.Value);
                            itemCmd.Parameters.AddWithValue("@OrigAt", src.CreatedAt);
                            itemId = Convert.ToInt64(await itemCmd.ExecuteScalarAsync(cancellationToken));
                        }

                        if (rawAttachmentsByMsg.TryGetValue(src.Id, out var srcAtts) && srcAtts.Count > 0)
                        {
                            for (var aIdx = 0; aIdx < srcAtts.Count; aIdx++)
                            {
                                var att = srcAtts[aIdx];
                                await using var attCmd = connection.CreateCommand();
                                attCmd.Transaction = tx;
                                attCmd.CommandText = """
INSERT INTO ChatForwardAttachments(ForwardItemId, OwnerConversationId, OwnerMessageId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder)
VALUES(@ItemId, @OwnerConvId, @OwnerMsgId, @FileName, @StoredPath, @ContentType, @FileSize, @DisplayKind, @SortOrder);
""";
                                attCmd.Parameters.AddWithValue("@ItemId", itemId);
                                attCmd.Parameters.AddWithValue("@OwnerConvId", targetConvId);
                                attCmd.Parameters.AddWithValue("@OwnerMsgId", msgId);
                                attCmd.Parameters.AddWithValue("@FileName", att.FileName);
                                attCmd.Parameters.AddWithValue("@StoredPath", att.StoredPath);
                                attCmd.Parameters.AddWithValue("@ContentType", att.ContentType);
                                attCmd.Parameters.AddWithValue("@FileSize", att.FileSize);
                                attCmd.Parameters.AddWithValue("@DisplayKind", att.DisplayKind);
                                attCmd.Parameters.AddWithValue("@SortOrder", aIdx);
                                await attCmd.ExecuteNonQueryAsync(cancellationToken);
                            }
                        }
                    }

                    lastInsertedMsgId = msgId;
                    lastInsertedAt = createdAt;
                    createdRawRows.Add(new RawMessageRow(msgId, targetConvId, user.Id, user.DisplayName, user.UserName, user.AvatarHue, "forward", bundleTitle, null, null, null, false, createdAt, newBundleId));
                }
                else
                {
                    foreach (var src in sourceRows)
                    {
                        if (src.Type == "forward" && src.ForwardBundleId.HasValue)
                        {
                            var fwdTitle = srcBundlePreviews.TryGetValue(src.ForwardBundleId.Value, out var bp) ? bp.Title : src.Content;
                            var (msgId, createdAt) = await InsertForwardedChatMessageInTxAsync(
                                connection, tx, targetConvId, user.Id, "forward", fwdTitle, null, null, cancellationToken);
                            var clonedBundleId = await CloneForwardBundleTreeInTxAsync(
                                connection, tx, src.ForwardBundleId.Value, targetConvId, msgId, cancellationToken);
                            await BindMessageForwardBundleInTxAsync(connection, tx, msgId, clonedBundleId, cancellationToken);

                            lastInsertedMsgId = msgId;
                            lastInsertedAt = createdAt;
                            createdRawRows.Add(new RawMessageRow(msgId, targetConvId, user.Id, user.DisplayName, user.UserName, user.AvatarHue, "forward", fwdTitle, null, null, null, false, createdAt, clonedBundleId));
                        }
                        else
                        {
                            var effectiveCode = (src.Type == "code" && string.IsNullOrEmpty(src.CodeContent)) ? src.Content : src.CodeContent;
                            var effectiveText = (src.Type == "code" && string.IsNullOrEmpty(src.CodeContent)) ? "" : src.Content;
                            var (msgId, createdAt) = await InsertForwardedChatMessageInTxAsync(
                                connection, tx, targetConvId, user.Id, src.Type, effectiveText, effectiveCode, src.CodeLang, cancellationToken);

                            if (rawAttachmentsByMsg.TryGetValue(src.Id, out var srcAtts) && srcAtts.Count > 0)
                            {
                                for (var aIdx = 0; aIdx < srcAtts.Count; aIdx++)
                                {
                                    var att = srcAtts[aIdx];
                                    await using var copyAttCmd = connection.CreateCommand();
                                    copyAttCmd.Transaction = tx;
                                    copyAttCmd.CommandText = """
INSERT INTO ChatAttachments(MessageId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder)
VALUES(@MessageId, @FileName, @StoredPath, @ContentType, @FileSize, @DisplayKind, @SortOrder);
""";
                                    copyAttCmd.Parameters.AddWithValue("@MessageId", msgId);
                                    copyAttCmd.Parameters.AddWithValue("@FileName", att.FileName);
                                    copyAttCmd.Parameters.AddWithValue("@StoredPath", att.StoredPath);
                                    copyAttCmd.Parameters.AddWithValue("@ContentType", att.ContentType);
                                    copyAttCmd.Parameters.AddWithValue("@FileSize", att.FileSize);
                                    copyAttCmd.Parameters.AddWithValue("@DisplayKind", att.DisplayKind);
                                    copyAttCmd.Parameters.AddWithValue("@SortOrder", aIdx);
                                    await copyAttCmd.ExecuteNonQueryAsync(cancellationToken);
                                }
                            }

                            lastInsertedMsgId = msgId;
                            lastInsertedAt = createdAt;
                            createdRawRows.Add(new RawMessageRow(msgId, targetConvId, user.Id, user.DisplayName, user.UserName, user.AvatarHue, src.Type, effectiveText, effectiveCode, src.CodeLang, null, false, createdAt, null));
                        }
                    }
                }

                if (!string.IsNullOrEmpty(trimmedComment))
                {
                    var (commentMsgId, commentAt) = await InsertForwardedChatMessageInTxAsync(
                        connection, tx, targetConvId, user.Id, "text", trimmedComment, null, null, cancellationToken);
                    lastInsertedMsgId = commentMsgId;
                    lastInsertedAt = commentAt;
                    createdRawRows.Add(new RawMessageRow(commentMsgId, targetConvId, user.Id, user.DisplayName, user.UserName, user.AvatarHue, "text", trimmedComment, null, null, null, false, commentAt, null));
                }

                await TouchConversationAfterSendInTxAsync(connection, tx, targetConvId, user.Id, lastInsertedMsgId, lastInsertedAt, cancellationToken);
                await tx.CommitAsync(cancellationToken);
            }

            var hydrated = await HydrateMessagesAsync(connection, targetConvId, user.Id, createdRawRows);
            var targetMemberIds = await LoadMemberIdsAsync(connection, targetConvId);
            results.Add(new ChatForwardTargetResult(targetConvId, hydrated, targetMemberIds));
        }

        return results;
    }

    /// <summary>
    /// 读取合并转发聊天记录合集详情（校验当前用户属于目标会话且关联顶层消息未撤回/未单向删除，支持嵌套子合集钻取）
    /// </summary>
    public async Task<ChatForwardBundleDetail> GetForwardBundleDetailAsync(CurrentUser user, long bundleId)
    {
        if (bundleId <= 0)
        {
            throw new ChatValidationException("无效的聊天记录合集编号。");
        }

        await using var connection = db.OpenConnection();
        string title;
        int itemCount;
        DateTime createdAt;

        await using (var headCmd = connection.CreateCommand())
        {
            headCmd.CommandText = """
SELECT fb.Title, fb.ItemCount, fb.CreatedAt
FROM ChatForwardBundles fb
JOIN ChatMessages m ON m.Id = fb.OwnerMessageId
JOIN ChatMembers cm ON cm.ConversationId = fb.OwnerConversationId AND cm.UserId = @UserId
WHERE fb.Id = @BundleId
  AND m.IsRecalled = 0
  AND NOT EXISTS (
      SELECT 1 FROM ChatMessageDeletions d
      WHERE d.MessageId = m.Id AND d.UserId = @UserId
  );
""";
            headCmd.Parameters.AddWithValue("@BundleId", bundleId);
            headCmd.Parameters.AddWithValue("@UserId", user.Id);
            await using var reader = await headCmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                throw new ChatValidationException("该聊天记录不存在、已被撤回或无权查看。");
            }

            title = reader.GetString(0);
            itemCount = reader.GetInt32(1);
            createdAt = DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc);
        }

        var rawItems = new List<(long Id, int SortOrder, int OrigSenderId, string SenderName, string SenderUserName, int Hue, string MsgType, string Content, string? CodeContent, string? CodeLang, long? NestedBundleId, DateTime OrigAt)>();
        await using (var itemsCmd = connection.CreateCommand())
        {
            itemsCmd.CommandText = """
SELECT Id, SortOrder, OriginalSenderId, SenderName, SenderUserName, SenderAvatarHue, MessageType, Content, CodeContent, CodeLanguage, NestedBundleId, OriginalCreatedAt
FROM ChatForwardItems
WHERE BundleId = @BundleId
ORDER BY SortOrder, Id;
""";
            itemsCmd.Parameters.AddWithValue("@BundleId", bundleId);
            await using var reader = await itemsCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                rawItems.Add((
                    reader.GetInt64(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt32(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetInt64(10),
                    DateTime.SpecifyKind(reader.GetDateTime(11), DateTimeKind.Utc)));
            }
        }

        var itemIds = rawItems.Select(x => x.Id).ToList();
        var attsByItem = await LoadForwardAttachmentsLookupAsync(connection, itemIds);
        var nestedIds = rawItems.Where(x => x.NestedBundleId.HasValue).Select(x => x.NestedBundleId!.Value).Distinct().ToList();
        var nestedPreviews = await LoadForwardBundlesPreviewLookupAsync(connection, nestedIds);

        var views = rawItems.Select(x =>
        {
            var codeLabel = !string.IsNullOrWhiteSpace(x.CodeContent)
                ? CodeLanguages.Label(string.IsNullOrWhiteSpace(x.CodeLang) ? "text" : x.CodeLang)
                : null;
            ChatForwardPreview? nested = null;
            if (x.NestedBundleId.HasValue)
            {
                nestedPreviews.TryGetValue(x.NestedBundleId.Value, out nested);
            }

            return new ChatForwardItemView(
                x.Id,
                x.SortOrder,
                x.OrigSenderId,
                x.SenderName,
                x.SenderUserName,
                AvatarTheme.InitialFor(x.SenderName, x.SenderUserName),
                x.Hue,
                x.MsgType,
                x.Content,
                x.CodeContent,
                x.CodeLang,
                codeLabel,
                x.OrigAt,
                attsByItem.GetValueOrDefault(x.Id) ?? [],
                nested);
        }).ToList();

        return new ChatForwardBundleDetail(bundleId, title, Math.Max(itemCount, views.Count), createdAt, views);
    }

    /// <summary>
    /// 校验当前用户是否有权下载或预览合并转发合集中的附件并返回路径元信息
    /// </summary>
    public async Task<ChatAttachmentDownload?> GetForwardAttachmentForDownloadAsync(CurrentUser user, int forwardAttachmentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT fa.Id, fa.OwnerConversationId, fa.FileName, fa.StoredPath, fa.ContentType, fa.DisplayKind
FROM ChatForwardAttachments fa
JOIN ChatMessages m ON m.Id = fa.OwnerMessageId
JOIN ChatMembers cm ON cm.ConversationId = fa.OwnerConversationId AND cm.UserId = @UserId
WHERE fa.Id = @AttachmentId AND m.IsRecalled = 0;
""";
        command.Parameters.AddWithValue("@AttachmentId", forwardAttachmentId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new ChatAttachmentDownload(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5));
    }

    /// <summary>
    /// 校验当前用户是否有权下载或预览聊天附件并返回路径元信息
    /// </summary>
    public async Task<ChatAttachmentDownload?> GetAttachmentForDownloadAsync(CurrentUser user, int attachmentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT a.Id, m.ConversationId, a.FileName, a.StoredPath, a.ContentType, a.DisplayKind
FROM ChatAttachments a
JOIN ChatMessages m ON m.Id = a.MessageId
JOIN ChatMembers cm ON cm.ConversationId = m.ConversationId AND cm.UserId = @UserId
WHERE a.Id = @AttachmentId AND m.IsRecalled = 0;
""";
        command.Parameters.AddWithValue("@AttachmentId", attachmentId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new ChatAttachmentDownload(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5));
    }

    /// <summary>
    /// 查询指定会话内的所有成员用户编号（需校验当前用户是否属于该会话）
    /// </summary>
    public async Task<IReadOnlyList<int>> GetMemberUserIdsAsync(int conversationId, int? requireMemberUserId = null)
    {
        await using var connection = db.OpenConnection();
        if (requireMemberUserId.HasValue)
        {
            await EnsureMemberAsync(connection, conversationId, requireMemberUserId.Value);
        }

        return await LoadMemberIdsAsync(connection, conversationId);
    }

    private static async Task<List<RawMessageRow>> QueryMessageRowsAsync(
        SqlConnection connection,
        int conversationId,
        int userId,
        string sql,
        int take,
        long? cursorId)
    {
        var list = new List<RawMessageRow>();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@Take", take);
        command.Parameters.AddWithValue("@ConvId", conversationId);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@CursorId", cursorId.HasValue ? cursorId.Value : DBNull.Value);

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new RawMessageRow(
                reader.GetInt64(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt32(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetInt64(10),
                reader.GetBoolean(11),
                DateTime.SpecifyKind(reader.GetDateTime(12), DateTimeKind.Utc),
                reader.FieldCount > 13 && !reader.IsDBNull(13) ? reader.GetInt64(13) : null));
        }

        return list;
    }

    private async Task<IReadOnlyList<ChatMessageView>> HydrateMessagesAsync(
        SqlConnection connection,
        int conversationId,
        int viewerUserId,
        IReadOnlyList<RawMessageRow> rows)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var msgIds = rows.Select(r => r.Id).Distinct().ToList();
        var replyIds = rows.Where(r => r.ReplyToId.HasValue).Select(r => r.ReplyToId!.Value).Distinct().ToList();
        var forwardBundleIds = rows.Where(r => !r.IsRecalled && r.ForwardBundleId.HasValue).Select(r => r.ForwardBundleId!.Value).Distinct().ToList();
        var attachmentsByMsg = await LoadAttachmentsLookupAsync(connection, msgIds);
        var mentionsByMsg = await LoadMentionsByMessageLookupAsync(connection, msgIds);
        var replyPreviews = await LoadMessagePreviewsAsync(connection, replyIds);
        var forwardBundlesByMsg = await LoadForwardBundlesPreviewLookupAsync(connection, forwardBundleIds);
        var memberReads = await LoadMemberReadPositionsAsync(connection, conversationId);
        var onlineIds = presence.GetOnlineUsers().Select(u => u.Id).ToHashSet();
        var nowUtc = DateTime.UtcNow;

        var list = new List<ChatMessageView>(rows.Count);
        foreach (var row in rows)
        {
            IReadOnlyList<ChatAttachmentView> attachments = row.IsRecalled
                ? Array.Empty<ChatAttachmentView>()
                : (attachmentsByMsg.GetValueOrDefault(row.Id) ?? []);

            ChatReplyPreview? replyTo = null;
            if (row.ReplyToId.HasValue && replyPreviews.TryGetValue(row.ReplyToId.Value, out var preview))
            {
                replyTo = preview;
            }

            // 向下兼容旧版纯代码消息（代码保存在 Content，CodeContent 为空）
            string effectiveText;
            string? effectiveCode;
            if (row.IsRecalled)
            {
                effectiveText = "";
                effectiveCode = null;
            }
            else if (row.Type == "code" && string.IsNullOrEmpty(row.CodeContent))
            {
                effectiveText = "";
                effectiveCode = row.Content;
            }
            else
            {
                effectiveText = row.Content;
                effectiveCode = row.CodeContent;
            }

            var otherMembers = memberReads.Where(m => m.UserId != row.SenderId).ToList();
            var readByCount = otherMembers.Count(m => m.LastReadMessageId >= row.Id);
            var codeLabel = !string.IsNullOrWhiteSpace(effectiveCode)
                ? CodeLanguages.Label(string.IsNullOrWhiteSpace(row.CodeLang) ? "text" : row.CodeLang)
                : null;

            var mentionInfo = mentionsByMsg.GetValueOrDefault(row.Id);
            IReadOnlyList<int> mentionedIds = row.IsRecalled || mentionInfo.UserIds is null ? [] : mentionInfo.UserIds;
            var isMentionAll = !row.IsRecalled && mentionInfo.IsMentionAll;
            ChatForwardPreview? forwardBundle = null;
            if (!row.IsRecalled && row.ForwardBundleId.HasValue)
            {
                forwardBundlesByMsg.TryGetValue(row.ForwardBundleId.Value, out forwardBundle);
            }

            list.Add(new ChatMessageView(
                row.Id,
                row.ConvId,
                row.SenderId,
                row.SenderName,
                row.SenderUserName,
                AvatarTheme.InitialFor(row.SenderName, row.SenderUserName),
                row.SenderHue,
                row.Type,
                effectiveText,
                effectiveCode,
                row.CodeLang,
                codeLabel,
                replyTo,
                row.IsRecalled,
                row.CreatedAt,
                row.Type != "system" && ChatRules.CanRecall(row.SenderId, viewerUserId, row.IsRecalled, row.CreatedAt, nowUtc),
                readByCount,
                otherMembers.Count,
                attachments,
                mentionedIds,
                isMentionAll,
                onlineIds.Contains(row.SenderId),
                forwardBundle));
        }

        return list;
    }

    private static async Task MarkMentionsReadInternalAsync(SqlConnection connection, int userId, int conversationId, long? messageId)
    {
        await using var cmd = connection.CreateCommand();
        if (messageId.HasValue && messageId.Value > 0)
        {
            cmd.CommandText = """
UPDATE ChatMessageMentions
SET IsRead = 1
WHERE ConversationId = @ConvId AND MentionedUserId = @UserId AND MessageId = @MsgId AND IsRead = 0;
""";
            cmd.Parameters.AddWithValue("@MsgId", messageId.Value);
        }
        else
        {
            cmd.CommandText = """
UPDATE ChatMessageMentions
SET IsRead = 1
WHERE ConversationId = @ConvId AND MentionedUserId = @UserId AND IsRead = 0;
""";
        }

        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@UserId", userId);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task DeleteEntireConversationInTxAsync(SqlConnection connection, SqlTransaction tx, int conversationId)
    {
        await using var cleanupCmd = connection.CreateCommand();
        cleanupCmd.Transaction = tx;
        cleanupCmd.CommandText = """
DELETE FROM ChatForwardAttachments WHERE OwnerConversationId = @ConvId;
DELETE FROM ChatForwardItems WHERE BundleId IN (SELECT Id FROM ChatForwardBundles WHERE OwnerConversationId = @ConvId);
DELETE FROM ChatForwardBundles WHERE OwnerConversationId = @ConvId;
DELETE FROM ChatMessageMentions WHERE ConversationId = @ConvId;
DELETE FROM ChatMessageDeletions WHERE MessageId IN (SELECT Id FROM ChatMessages WHERE ConversationId = @ConvId);
DELETE FROM ChatAttachments WHERE MessageId IN (SELECT Id FROM ChatMessages WHERE ConversationId = @ConvId);
DELETE FROM ChatMessages WHERE ConversationId = @ConvId;
DELETE FROM ChatMembers WHERE ConversationId = @ConvId;
DELETE FROM ChatConversations WHERE Id = @ConvId;
""";
        cleanupCmd.Parameters.AddWithValue("@ConvId", conversationId);
        await cleanupCmd.ExecuteNonQueryAsync();
    }

    private static async Task EnsureMemberAsync(SqlConnection connection, int conversationId, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(1) FROM ChatMembers WHERE ConversationId = @ConvId AND UserId = @UserId;";
        command.Parameters.AddWithValue("@ConvId", conversationId);
        command.Parameters.AddWithValue("@UserId", userId);
        if (Convert.ToInt32(await command.ExecuteScalarAsync()) == 0)
        {
            throw new ChatValidationException("你不在该会话中，无权操作。");
        }
    }

    private static async Task<(string ConversationType, string MemberRole)> EnsureMemberWithMetaAsync(SqlConnection connection, int conversationId, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT c.ConversationType, cm.MemberRole
FROM ChatMembers cm
JOIN ChatConversations c ON c.Id = cm.ConversationId
WHERE cm.ConversationId = @ConvId AND cm.UserId = @UserId;
""";
        command.Parameters.AddWithValue("@ConvId", conversationId);
        command.Parameters.AddWithValue("@UserId", userId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            throw new ChatValidationException("你不在该会话中，无权操作。");
        }

        return (reader.GetString(0), reader.GetString(1));
    }

    private static async Task<List<int>> LoadMemberIdsAsync(SqlConnection connection, int conversationId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId FROM ChatMembers WHERE ConversationId = @ConvId ORDER BY JoinedAt, UserId;";
        command.Parameters.AddWithValue("@ConvId", conversationId);
        var ids = new List<int>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetInt32(0));
        }

        return ids;
    }

    private static async Task<List<(int UserId, long LastReadMessageId)>> LoadMemberReadPositionsAsync(SqlConnection connection, int conversationId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId, LastReadMessageId FROM ChatMembers WHERE ConversationId = @ConvId;";
        command.Parameters.AddWithValue("@ConvId", conversationId);
        var list = new List<(int, long)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add((reader.GetInt32(0), reader.GetInt64(1)));
        }

        return list;
    }

    private static async Task<Dictionary<int, List<long>>> LoadUnreadMentionsByConversationAsync(
        SqlConnection connection,
        int userId,
        IReadOnlyList<int> conversationIds)
    {
        var map = new Dictionary<int, List<long>>();
        if (conversationIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", conversationIds.Select((_, idx) => $"@MC{idx}"));
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
SELECT mm.ConversationId, mm.MessageId
FROM ChatMessageMentions mm
JOIN ChatMessages m ON m.Id = mm.MessageId
WHERE mm.MentionedUserId = @UserId
  AND mm.IsRead = 0
  AND mm.ConversationId IN ({idParams})
  AND m.IsRecalled = 0
  AND NOT EXISTS (
      SELECT 1 FROM ChatMessageDeletions d
      WHERE d.MessageId = mm.MessageId AND d.UserId = @UserId
  )
ORDER BY mm.MessageId ASC;
""";
        cmd.Parameters.AddWithValue("@UserId", userId);
        for (var i = 0; i < conversationIds.Count; i++)
        {
            cmd.Parameters.AddWithValue($"@MC{i}", conversationIds[i]);
        }

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var convId = reader.GetInt32(0);
            var msgId = reader.GetInt64(1);
            if (!map.TryGetValue(convId, out var list))
            {
                list = [];
                map[convId] = list;
            }

            if (!list.Contains(msgId))
            {
                list.Add(msgId);
            }
        }

        return map;
    }

    private static async Task<Dictionary<long, (List<int>? UserIds, bool IsMentionAll)>> LoadMentionsByMessageLookupAsync(
        SqlConnection connection,
        IReadOnlyList<long> messageIds)
    {
        var map = new Dictionary<long, (List<int>? UserIds, bool IsMentionAll)>();
        if (messageIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", messageIds.Select((_, idx) => $"@MM{idx}"));
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
SELECT MessageId, MentionedUserId, IsMentionAll
FROM ChatMessageMentions
WHERE MessageId IN ({idParams})
ORDER BY Id;
""";
        for (var i = 0; i < messageIds.Count; i++)
        {
            cmd.Parameters.AddWithValue($"@MM{i}", messageIds[i]);
        }

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var msgId = reader.GetInt64(0);
            var uid = reader.GetInt32(1);
            var isAll = reader.GetBoolean(2);
            if (!map.TryGetValue(msgId, out var entry))
            {
                entry = ([], isAll);
            }

            if (!entry.UserIds!.Contains(uid))
            {
                entry.UserIds.Add(uid);
            }

            map[msgId] = (entry.UserIds, entry.IsMentionAll || isAll);
        }

        return map;
    }

    private static async Task<Dictionary<int, List<ChatMemberView>>> LoadMembersLookupAsync(
        SqlConnection connection,
        IReadOnlyList<int> conversationIds,
        HashSet<int> onlineIds)
    {
        var map = new Dictionary<int, List<ChatMemberView>>();
        if (conversationIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", conversationIds.Select((_, idx) => $"@C{idx}"));
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
SELECT cm.ConversationId, u.Id, u.UserName, u.DisplayName, ISNULL(u.AvatarHue, 204), cm.MemberRole, cm.LastReadMessageId
FROM ChatMembers cm
JOIN Users u ON u.Id = cm.UserId
WHERE cm.ConversationId IN ({idParams})
ORDER BY CASE WHEN cm.MemberRole = N'owner' THEN 0 ELSE 1 END, cm.JoinedAt, u.Id;
""";
        for (var i = 0; i < conversationIds.Count; i++)
        {
            command.Parameters.AddWithValue($"@C{i}", conversationIds[i]);
        }

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var convId = reader.GetInt32(0);
            var userId = reader.GetInt32(1);
            var userName = reader.GetString(2);
            var displayName = reader.GetString(3);
            var hue = reader.GetInt32(4);
            var role = reader.GetString(5);
            var lastRead = reader.GetInt64(6);

            if (!map.TryGetValue(convId, out var list))
            {
                list = [];
                map[convId] = list;
            }

            list.Add(new ChatMemberView(
                userId,
                userName,
                displayName,
                AvatarTheme.InitialFor(displayName, userName),
                hue,
                role,
                onlineIds.Contains(userId),
                lastRead));
        }

        return map;
    }

    private static async Task<Dictionary<long, List<ChatAttachmentView>>> LoadAttachmentsLookupAsync(
        SqlConnection connection,
        IReadOnlyList<long> messageIds)
    {
        var map = new Dictionary<long, List<ChatAttachmentView>>();
        if (messageIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", messageIds.Select((_, idx) => $"@M{idx}"));
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
SELECT Id, MessageId, FileName, ContentType, FileSize, DisplayKind
FROM ChatAttachments
WHERE MessageId IN ({idParams})
ORDER BY SortOrder, Id;
""";
        for (var i = 0; i < messageIds.Count; i++)
        {
            command.Parameters.AddWithValue($"@M{i}", messageIds[i]);
        }

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt32(0);
            var msgId = reader.GetInt64(1);
            var fileName = reader.GetString(2);
            var contentType = reader.GetString(3);
            var fileSize = reader.GetInt64(4);
            var displayKind = reader.GetString(5);

            if (!map.TryGetValue(msgId, out var list))
            {
                list = [];
                map[msgId] = list;
            }

            list.Add(new ChatAttachmentView(
                id,
                fileName,
                contentType,
                fileSize,
                displayKind,
                $"/chat-attachments/{id}/download?inline=1",
                $"/chat-attachments/{id}/download"));
        }

        return map;
    }

    private static async Task<Dictionary<long, ChatReplyPreview>> LoadMessagePreviewsAsync(
        SqlConnection connection,
        IReadOnlyList<long> messageIds)
    {
        var map = new Dictionary<long, ChatReplyPreview>();
        if (messageIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", messageIds.Select((_, idx) => $"@P{idx}"));
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
SELECT m.Id, m.SenderId, u.DisplayName, m.MessageType, m.Content, m.CodeContent, m.CodeLanguage, m.IsRecalled,
       (SELECT COUNT(1) FROM ChatAttachments a1 WHERE a1.MessageId = m.Id AND a1.DisplayKind = N'image') AS ImgCnt,
       (SELECT COUNT(1) FROM ChatAttachments a2 WHERE a2.MessageId = m.Id AND a2.DisplayKind <> N'image') AS FileCnt,
       (SELECT TOP 1 a3.FileName FROM ChatAttachments a3 WHERE a3.MessageId = m.Id AND a3.DisplayKind <> N'image' ORDER BY a3.SortOrder, a3.Id) AS FirstFileName
FROM ChatMessages m
JOIN Users u ON u.Id = m.SenderId
WHERE m.Id IN ({idParams});
""";
        for (var i = 0; i < messageIds.Count; i++)
        {
            command.Parameters.AddWithValue($"@P{i}", messageIds[i]);
        }

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt64(0);
            var senderId = reader.GetInt32(1);
            var senderName = reader.GetString(2);
            var msgType = reader.GetString(3);
            var content = reader.GetString(4);
            var codeContent = reader.IsDBNull(5) ? null : reader.GetString(5);
            var codeLang = reader.IsDBNull(6) ? null : reader.GetString(6);
            var isRecalled = reader.GetBoolean(7);
            var imgCnt = reader.GetInt32(8);
            var fileCnt = reader.GetInt32(9);
            var firstFileName = reader.IsDBNull(10) ? null : reader.GetString(10);
            var previewText = ChatRules.BuildRichPreviewText(msgType, content, isRecalled, codeContent, codeLang, imgCnt, fileCnt, firstFileName);
            map[id] = new ChatReplyPreview(id, senderId, senderName, msgType, previewText, isRecalled);
        }

        return map;
    }

    private static async Task InsertSystemMessageInTxAsync(
        SqlConnection connection,
        SqlTransaction tx,
        int conversationId,
        int actorUserId,
        string text)
    {
        long msgId;
        DateTime createdAt;
        await using (var insertMsg = connection.CreateCommand())
        {
            insertMsg.Transaction = tx;
            insertMsg.CommandText = """
INSERT INTO ChatMessages(ConversationId, SenderId, MessageType, Content)
OUTPUT INSERTED.Id, INSERTED.CreatedAt
VALUES(@ConvId, @SenderId, N'system', @Content);
""";
            insertMsg.Parameters.AddWithValue("@ConvId", conversationId);
            insertMsg.Parameters.AddWithValue("@SenderId", actorUserId);
            insertMsg.Parameters.AddWithValue("@Content", text);

            await using var reader = await insertMsg.ExecuteReaderAsync();
            await reader.ReadAsync();
            msgId = reader.GetInt64(0);
            createdAt = DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc);
        }

        await using var updateConv = connection.CreateCommand();
        updateConv.Transaction = tx;
        updateConv.CommandText = "UPDATE ChatConversations SET LastMessageId = @MsgId, LastMessageAt = @CreatedAt WHERE Id = @ConvId;";
        updateConv.Parameters.AddWithValue("@MsgId", msgId);
        updateConv.Parameters.AddWithValue("@CreatedAt", createdAt);
        updateConv.Parameters.AddWithValue("@ConvId", conversationId);
        await updateConv.ExecuteNonQueryAsync();
    }

    private static async Task<(long MessageId, DateTime CreatedAt)> InsertForwardedChatMessageInTxAsync(
        SqlConnection connection,
        SqlTransaction tx,
        int conversationId,
        int senderId,
        string messageType,
        string content,
        string? codeContent,
        string? codeLang,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
INSERT INTO ChatMessages(ConversationId, SenderId, MessageType, Content, CodeContent, CodeLanguage)
OUTPUT INSERTED.Id, INSERTED.CreatedAt
VALUES(@ConvId, @SenderId, @MsgType, @Content, @CodeContent, @CodeLang);
""";
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@SenderId", senderId);
        cmd.Parameters.AddWithValue("@MsgType", messageType);
        cmd.Parameters.AddWithValue("@Content", content);
        cmd.Parameters.AddWithValue("@CodeContent", string.IsNullOrEmpty(codeContent) ? DBNull.Value : codeContent);
        cmd.Parameters.AddWithValue("@CodeLang", string.IsNullOrEmpty(codeLang) ? DBNull.Value : codeLang);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetInt64(0), DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc));
    }

    private static async Task BindMessageForwardBundleInTxAsync(
        SqlConnection connection,
        SqlTransaction tx,
        long messageId,
        long bundleId,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE ChatMessages SET ForwardBundleId = @BundleId WHERE Id = @MsgId;";
        cmd.Parameters.AddWithValue("@BundleId", bundleId);
        cmd.Parameters.AddWithValue("@MsgId", messageId);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task TouchConversationAfterSendInTxAsync(
        SqlConnection connection,
        SqlTransaction tx,
        int conversationId,
        int senderId,
        long lastMessageId,
        DateTime lastMessageAt,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
UPDATE ChatConversations
SET LastMessageId = @MsgId, LastMessageAt = @CreatedAt
WHERE Id = @ConvId;

UPDATE ChatMembers
SET HiddenAt = NULL,
    ManualUnread = CASE WHEN UserId = @SenderId THEN 0 ELSE ManualUnread END,
    LastReadMessageId = CASE WHEN UserId = @SenderId AND LastReadMessageId < @MsgId THEN @MsgId ELSE LastReadMessageId END
WHERE ConversationId = @ConvId;
""";
        cmd.Parameters.AddWithValue("@MsgId", lastMessageId);
        cmd.Parameters.AddWithValue("@CreatedAt", lastMessageAt);
        cmd.Parameters.AddWithValue("@ConvId", conversationId);
        cmd.Parameters.AddWithValue("@SenderId", senderId);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> CloneForwardBundleTreeInTxAsync(
        SqlConnection connection,
        SqlTransaction tx,
        long sourceBundleId,
        int newOwnerConvId,
        long newOwnerMsgId,
        CancellationToken cancellationToken,
        int guardDepth = 0)
    {
        if (guardDepth > ChatRules.MaxForwardNestingDepth)
        {
            throw new ChatValidationException("聊天记录嵌套层级过深。");
        }

        string title;
        string previewJson;
        int itemCount;
        int depth;
        await using (var readHead = connection.CreateCommand())
        {
            readHead.Transaction = tx;
            readHead.CommandText = "SELECT Title, PreviewLinesJson, ItemCount, Depth FROM ChatForwardBundles WHERE Id = @Bid;";
            readHead.Parameters.AddWithValue("@Bid", sourceBundleId);
            await using var r = await readHead.ExecuteReaderAsync(cancellationToken);
            if (!await r.ReadAsync(cancellationToken))
            {
                throw new ChatValidationException("嵌套转发的源聊天记录不存在。");
            }

            title = r.GetString(0);
            previewJson = r.GetString(1);
            itemCount = r.GetInt32(2);
            depth = r.GetInt32(3);
        }

        long clonedBundleId;
        await using (var insHead = connection.CreateCommand())
        {
            insHead.Transaction = tx;
            insHead.CommandText = """
INSERT INTO ChatForwardBundles(OwnerConversationId, OwnerMessageId, Title, PreviewLinesJson, ItemCount, Depth)
OUTPUT INSERTED.Id
VALUES(@OwnerConvId, @OwnerMsgId, @Title, @PreviewJson, @ItemCount, @Depth);
""";
            insHead.Parameters.AddWithValue("@OwnerConvId", newOwnerConvId);
            insHead.Parameters.AddWithValue("@OwnerMsgId", newOwnerMsgId);
            insHead.Parameters.AddWithValue("@Title", title);
            insHead.Parameters.AddWithValue("@PreviewJson", previewJson);
            insHead.Parameters.AddWithValue("@ItemCount", itemCount);
            insHead.Parameters.AddWithValue("@Depth", depth);
            clonedBundleId = Convert.ToInt64(await insHead.ExecuteScalarAsync(cancellationToken));
        }

        var items = new List<(long OldItemId, int SortOrder, int OrigSenderId, string SenderName, string SenderUserName, int Hue, string MsgType, string Content, string? CodeContent, string? CodeLang, long? NestedBundleId, DateTime OrigAt)>();
        await using (var readItems = connection.CreateCommand())
        {
            readItems.Transaction = tx;
            readItems.CommandText = """
SELECT Id, SortOrder, OriginalSenderId, SenderName, SenderUserName, SenderAvatarHue, MessageType, Content, CodeContent, CodeLanguage, NestedBundleId, OriginalCreatedAt
FROM ChatForwardItems
WHERE BundleId = @Bid
ORDER BY SortOrder, Id;
""";
            readItems.Parameters.AddWithValue("@Bid", sourceBundleId);
            await using var r = await readItems.ExecuteReaderAsync(cancellationToken);
            while (await r.ReadAsync(cancellationToken))
            {
                items.Add((
                    r.GetInt64(0),
                    r.GetInt32(1),
                    r.GetInt32(2),
                    r.GetString(3),
                    r.GetString(4),
                    r.GetInt32(5),
                    r.GetString(6),
                    r.GetString(7),
                    r.IsDBNull(8) ? null : r.GetString(8),
                    r.IsDBNull(9) ? null : r.GetString(9),
                    r.IsDBNull(10) ? null : r.GetInt64(10),
                    DateTime.SpecifyKind(r.GetDateTime(11), DateTimeKind.Utc)));
            }
        }

        foreach (var it in items)
        {
            long? clonedNested = null;
            if (it.NestedBundleId.HasValue)
            {
                clonedNested = await CloneForwardBundleTreeInTxAsync(
                    connection, tx, it.NestedBundleId.Value, newOwnerConvId, newOwnerMsgId, cancellationToken, guardDepth + 1);
            }

            long newItemId;
            await using (var insItem = connection.CreateCommand())
            {
                insItem.Transaction = tx;
                insItem.CommandText = """
INSERT INTO ChatForwardItems(BundleId, SortOrder, OriginalSenderId, SenderName, SenderUserName, SenderAvatarHue, MessageType, Content, CodeContent, CodeLanguage, NestedBundleId, OriginalCreatedAt)
OUTPUT INSERTED.Id
VALUES(@BundleId, @SortOrder, @OrigSenderId, @SenderName, @SenderUserName, @Hue, @MsgType, @Content, @CodeContent, @CodeLang, @NestedId, @OrigAt);
""";
                insItem.Parameters.AddWithValue("@BundleId", clonedBundleId);
                insItem.Parameters.AddWithValue("@SortOrder", it.SortOrder);
                insItem.Parameters.AddWithValue("@OrigSenderId", it.OrigSenderId);
                insItem.Parameters.AddWithValue("@SenderName", it.SenderName);
                insItem.Parameters.AddWithValue("@SenderUserName", it.SenderUserName);
                insItem.Parameters.AddWithValue("@Hue", it.Hue);
                insItem.Parameters.AddWithValue("@MsgType", it.MsgType);
                insItem.Parameters.AddWithValue("@Content", it.Content);
                insItem.Parameters.AddWithValue("@CodeContent", string.IsNullOrEmpty(it.CodeContent) ? DBNull.Value : it.CodeContent);
                insItem.Parameters.AddWithValue("@CodeLang", string.IsNullOrEmpty(it.CodeLang) ? DBNull.Value : it.CodeLang);
                insItem.Parameters.AddWithValue("@NestedId", clonedNested.HasValue ? clonedNested.Value : DBNull.Value);
                insItem.Parameters.AddWithValue("@OrigAt", it.OrigAt);
                newItemId = Convert.ToInt64(await insItem.ExecuteScalarAsync(cancellationToken));
            }

            await using var copyAtts = connection.CreateCommand();
            copyAtts.Transaction = tx;
            copyAtts.CommandText = """
INSERT INTO ChatForwardAttachments(ForwardItemId, OwnerConversationId, OwnerMessageId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder)
SELECT @NewItemId, @OwnerConvId, @OwnerMsgId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder
FROM ChatForwardAttachments
WHERE ForwardItemId = @OldItemId
ORDER BY SortOrder, Id;
""";
            copyAtts.Parameters.AddWithValue("@NewItemId", newItemId);
            copyAtts.Parameters.AddWithValue("@OwnerConvId", newOwnerConvId);
            copyAtts.Parameters.AddWithValue("@OwnerMsgId", newOwnerMsgId);
            copyAtts.Parameters.AddWithValue("@OldItemId", it.OldItemId);
            await copyAtts.ExecuteNonQueryAsync(cancellationToken);
        }

        return clonedBundleId;
    }

    private static async Task<Dictionary<long, List<RawAttachmentMeta>>> LoadRawAttachmentMetasAsync(
        SqlConnection connection,
        IReadOnlyList<long> messageIds,
        CancellationToken cancellationToken)
    {
        var map = new Dictionary<long, List<RawAttachmentMeta>>();
        if (messageIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", messageIds.Select((_, idx) => $"@RA{idx}"));
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
SELECT MessageId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder
FROM ChatAttachments
WHERE MessageId IN ({idParams})
ORDER BY SortOrder, Id;
""";
        for (var i = 0; i < messageIds.Count; i++)
        {
            cmd.Parameters.AddWithValue($"@RA{i}", messageIds[i]);
        }

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var msgId = reader.GetInt64(0);
            if (!map.TryGetValue(msgId, out var list))
            {
                list = [];
                map[msgId] = list;
            }

            list.Add(new RawAttachmentMeta(
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.GetString(5),
                reader.GetInt32(6)));
        }

        return map;
    }

    private static async Task<Dictionary<long, ChatForwardPreview>> LoadForwardBundlesPreviewLookupAsync(
        SqlConnection connection,
        IReadOnlyList<long> bundleIds)
    {
        var map = new Dictionary<long, ChatForwardPreview>();
        if (bundleIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", bundleIds.Select((_, idx) => $"@FB{idx}"));
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
SELECT Id, Title, ItemCount, PreviewLinesJson
FROM ChatForwardBundles
WHERE Id IN ({idParams});
""";
        for (var i = 0; i < bundleIds.Count; i++)
        {
            cmd.Parameters.AddWithValue($"@FB{i}", bundleIds[i]);
        }

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt64(0);
            var title = reader.GetString(1);
            var count = reader.GetInt32(2);
            var json = reader.GetString(3);
            IReadOnlyList<string> lines;
            try
            {
                lines = JsonSerializer.Deserialize<List<string>>(json) ?? [];
            }
            catch
            {
                lines = [];
            }

            map[id] = new ChatForwardPreview(id, title, count, lines);
        }

        return map;
    }

    private static async Task<Dictionary<long, List<ChatAttachmentView>>> LoadForwardAttachmentsLookupAsync(
        SqlConnection connection,
        IReadOnlyList<long> forwardItemIds)
    {
        var map = new Dictionary<long, List<ChatAttachmentView>>();
        if (forwardItemIds.Count == 0)
        {
            return map;
        }

        var idParams = string.Join(", ", forwardItemIds.Select((_, idx) => $"@FA{idx}"));
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
SELECT Id, ForwardItemId, FileName, ContentType, FileSize, DisplayKind
FROM ChatForwardAttachments
WHERE ForwardItemId IN ({idParams})
ORDER BY SortOrder, Id;
""";
        for (var i = 0; i < forwardItemIds.Count; i++)
        {
            cmd.Parameters.AddWithValue($"@FA{i}", forwardItemIds[i]);
        }

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt32(0);
            var itemId = reader.GetInt64(1);
            var fileName = reader.GetString(2);
            var contentType = reader.GetString(3);
            var fileSize = reader.GetInt64(4);
            var displayKind = reader.GetString(5);

            if (!map.TryGetValue(itemId, out var list))
            {
                list = [];
                map[itemId] = list;
            }

            list.Add(new ChatAttachmentView(
                id,
                fileName,
                contentType,
                fileSize,
                displayKind,
                $"/chat-forward-attachments/{id}/download?inline=1",
                $"/chat-forward-attachments/{id}/download"));
        }

        return map;
    }
}
