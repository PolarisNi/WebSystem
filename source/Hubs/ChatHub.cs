using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using WebSystem.Services;

namespace WebSystem.Hubs;

/// <summary>
/// 即时聊天实时通信 SignalR 集线器，负责连接心跳、已读回执广播与正在输入状态提示
/// </summary>
[Authorize]
public sealed class ChatHub(ChatService chatService, OnlinePresenceService presence) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var user = Context.User?.ToCurrentUser();
        if (user is not null)
        {
            presence.Touch(user);
        }

        await base.OnConnectedAsync();
    }

    /// <summary>
    /// 标记指定会话消息已读，并向成员推送已读回执及更新个人未读总数
    /// </summary>
    public async Task MarkRead(int conversationId, long? upToMessageId = null)
    {
        var user = Context.User?.ToCurrentUser();
        if (user is null)
        {
            return;
        }

        try
        {
            var receipt = await chatService.MarkReadAsync(user, conversationId, upToMessageId);
            var userIds = receipt.MemberUserIds.Select(id => id.ToString()).ToList();
            await Clients.Users(userIds).SendAsync("ReceiveReadReceipt", new
            {
                conversationId = receipt.ConversationId,
                userId = receipt.UserId,
                lastReadMessageId = receipt.LastReadMessageId
            });
            var unreadTotal = await chatService.GetTotalUnreadCountAsync(user.Id);
            await Clients.Caller.SendAsync("ReceiveUnreadTotal", unreadTotal);
        }
        catch (ChatValidationException)
        {
            // 无权或会话不存在时静默忽略
        }
    }

    /// <summary>
    /// 向同会话其他成员广播“正在输入”状态提示
    /// </summary>
    public async Task SendTyping(int conversationId)
    {
        var user = Context.User?.ToCurrentUser();
        if (user is null)
        {
            return;
        }

        try
        {
            var memberIds = await chatService.GetMemberUserIdsAsync(conversationId, user.Id);
            var targets = memberIds.Where(id => id != user.Id).Select(id => id.ToString()).ToList();
            if (targets.Count == 0)
            {
                return;
            }

            await Clients.Users(targets).SendAsync("ReceiveTyping", new
            {
                conversationId,
                userId = user.Id,
                displayName = user.DisplayName,
                at = DateTimeOffset.UtcNow
            });
        }
        catch (ChatValidationException)
        {
            // 无权或会话不存在时静默忽略
        }
    }
}
