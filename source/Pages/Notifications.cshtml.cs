using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 消息通知中心页面模型
/// </summary>
public sealed class NotificationsModel(WorkspaceService workspaceService) : PageModel
{
    public IReadOnlyList<NotificationSummary> Notifications { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var user = User.ToCurrentUser()!;
        Notifications = await workspaceService.GetNotificationsAsync(user);
        await workspaceService.MarkNotificationsReadAsync(user);
    }

    public async Task<IActionResult> OnPostDeleteAsync(int notificationId)
    {
        await workspaceService.DeleteNotificationAsync(notificationId, User.ToCurrentUser()!);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostMarkAllReadAsync()
    {
        await workspaceService.MarkNotificationsReadAsync(User.ToCurrentUser()!);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAllAsync()
    {
        await workspaceService.DeleteAllNotificationsAsync(User.ToCurrentUser()!);
        return RedirectToPage();
    }
}
