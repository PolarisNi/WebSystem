using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using WebSystem.Services;

namespace WebSystem.Hubs;

/// <summary>
/// 在线表格实时协同 SignalR 集线器，负责广播成员加入、单元格编辑状态及保存通知
/// </summary>
[Authorize]
public sealed class DocumentHub(WorkspaceService workspaceService) : Hub
{
    public async Task JoinDocument(int documentId)
    {
        var user = Context.User?.ToCurrentUser();
        if (user is null || !await workspaceService.DocumentExistsAsync(documentId))
        {
            throw new HubException("无法加入该表格协作通道。");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(documentId));
        await Clients.OthersInGroup(GroupName(documentId)).SendAsync("ReceiveUserJoined", DocumentActor.From(user));
    }

    public async Task LeaveDocument(int documentId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupName(documentId));
    }

    public async Task BeginCellEdit(DocumentEditActivity activity)
    {
        var user = Context.User?.ToCurrentUser();
        if (user is null || !await workspaceService.CanEditDocumentAsync(activity.DocumentId, user))
        {
            return;
        }

        await Clients.OthersInGroup(GroupName(activity.DocumentId)).SendAsync(
            "ReceiveCellEditing",
            activity with
            {
                UserId = user.Id,
                UserName = user.UserName,
                DisplayName = user.DisplayName,
                AvatarHue = user.AvatarHue,
                At = DateTimeOffset.UtcNow
            });
    }

    public static string GroupName(int documentId) => $"document:{documentId}";
}

public sealed record DocumentEditActivity(
    int DocumentId,
    int SheetIndex,
    int Row,
    int Column,
    int UserId,
    string UserName,
    string DisplayName,
    int AvatarHue,
    DateTimeOffset At);

public sealed record DocumentActor(int Id, string UserName, string DisplayName, int AvatarHue)
{
    public static DocumentActor From(CurrentUser user) => new(user.Id, user.UserName, user.DisplayName, user.AvatarHue);
}
