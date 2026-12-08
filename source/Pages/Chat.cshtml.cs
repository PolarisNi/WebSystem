using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

/// <summary>
/// 即时聊天工作台页面模型，负责首屏会话、联系人数据装配、直达私聊与跨页 @ 消息定位路由
/// </summary>
[Authorize]
public sealed class ChatModel(ChatService chatService) : PageModel
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public CurrentUser CurrentUser { get; private set; } = default!;
    public int? InitialConversationId { get; private set; }
    public long? InitialTargetMessageId { get; private set; }
    public IReadOnlyList<ChatUserOption> Contacts { get; private set; } = [];
    public IReadOnlyList<ChatConversationSummary> Conversations { get; private set; } = [];
    public string InitialDataJson { get; private set; } = "{}";

    public async Task<IActionResult> OnGetAsync(int? conversationId = null, int? peerId = null, long? messageId = null)
    {
        var user = User.ToCurrentUser();
        if (user is null)
        {
            return RedirectToPage("/Login");
        }

        CurrentUser = user;
        if (peerId.HasValue && peerId.Value != user.Id)
        {
            try
            {
                var direct = await chatService.EnsureDirectConversationAsync(user, peerId.Value);
                InitialConversationId = direct.Id;
            }
            catch (ChatValidationException)
            {
                // 目标成员不可用时忽略直达参数，正常展示会话列表
            }
        }

        if (conversationId.HasValue && !InitialConversationId.HasValue)
        {
            // 若用户通过跨页 @ 提醒点入了一个此前被手动隐藏的会话，先尝试解除隐藏
            await chatService.UnhideConversationIfMemberAsync(user, conversationId.Value);
        }

        Contacts = await chatService.GetContactsAsync(user);
        Conversations = await chatService.GetConversationsAsync(user);

        if (!InitialConversationId.HasValue && conversationId.HasValue && Conversations.Any(c => c.Id == conversationId.Value))
        {
            InitialConversationId = conversationId.Value;
        }
        else if (!InitialConversationId.HasValue && Conversations.Count > 0)
        {
            InitialConversationId = Conversations[0].Id;
        }

        if (messageId.HasValue && messageId.Value > 0 && InitialConversationId.HasValue)
        {
            InitialTargetMessageId = messageId.Value;
        }

        var initialMessages = InitialConversationId.HasValue
            ? await chatService.GetMessagesAsync(user, InitialConversationId.Value, aroundId: InitialTargetMessageId)
            : [];

        InitialDataJson = JsonSerializer.Serialize(new
        {
            currentUser = new
            {
                id = user.Id,
                userName = user.UserName,
                displayName = user.DisplayName,
                avatarHue = user.AvatarHue,
                isAdmin = user.IsAdmin
            },
            initialConversationId = InitialConversationId,
            initialTargetMessageId = InitialTargetMessageId,
            conversations = Conversations,
            contacts = Contacts,
            codeLanguages = CodeLanguages.Choices.Select(c => new { value = c.Value, label = c.Label, highlight = c.Highlight }),
            initialMessages
        }, JsonOptions);

        return Page();
    }
}
