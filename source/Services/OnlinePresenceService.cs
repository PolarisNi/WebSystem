namespace WebSystem.Services;

/// <summary>
/// 在线成员心跳与活跃状态缓存服务
/// </summary>
public sealed class OnlinePresenceService
{
    private static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(90);
    private readonly object gate = new();
    private readonly Dictionary<int, OnlineUser> users = [];

    public void Touch(CurrentUser user)
    {
        lock (gate)
        {
            Prune(DateTimeOffset.UtcNow);
            users[user.Id] = new OnlineUser(
                user.Id,
                user.UserName,
                user.DisplayName,
                AvatarTheme.InitialFor(user.DisplayName, user.UserName),
                user.AvatarHue,
                DateTimeOffset.UtcNow,
                true);
        }
    }

    public void Remove(CurrentUser? user)
    {
        if (user is null)
        {
            return;
        }

        lock (gate)
        {
            users.Remove(user.Id);
        }
    }

    public IReadOnlyList<OnlineUser> GetOnlineUsers(int? currentUserId = null)
    {
        lock (gate)
        {
            Prune(DateTimeOffset.UtcNow);
            return users.Values
                .OrderByDescending(user => currentUserId.HasValue && user.Id == currentUserId.Value)
                .ThenByDescending(user => user.LastSeen)
                .ThenBy(user => user.DisplayName)
                .Select(user => user with { IsCurrentUser = currentUserId.HasValue && user.Id == currentUserId.Value })
                .ToList();
        }
    }

    private void Prune(DateTimeOffset now)
    {
        var expiredIds = users
            .Where(item => now - item.Value.LastSeen > OnlineWindow)
            .Select(item => item.Key)
            .ToList();

        foreach (var id in expiredIds)
        {
            users.Remove(id);
        }
    }
}

public sealed record OnlineUser(
    int Id,
    string UserName,
    string DisplayName,
    string Initial,
    int AvatarHue,
    DateTimeOffset LastSeen,
    bool IsCurrentUser);
