using System.Security.Claims;

namespace WebSystem.Services;

/// <summary>
/// 当前登录用户信息模型及头像主题生成工具
/// </summary>
public sealed record CurrentUser(int Id, string UserName, string DisplayName, string Role, bool CanPost, int AvatarHue = 204)
{
    public bool IsAdmin => Role == "Admin";
}

public static class UserClaims
{
    public static CurrentUser? ToCurrentUser(this ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var idText = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(idText, out var id))
        {
            return null;
        }

        return new CurrentUser(
            id,
            principal.FindFirstValue(ClaimTypes.Name) ?? "",
            principal.FindFirstValue("displayName") ?? "",
            principal.FindFirstValue(ClaimTypes.Role) ?? "User",
            principal.FindFirstValue("canPost") == "true",
            int.TryParse(principal.FindFirstValue("avatarHue"), out var avatarHue)
                ? avatarHue
                : AvatarTheme.HueFor(principal.FindFirstValue(ClaimTypes.Name) ?? id.ToString()));
    }
}

public static class AvatarTheme
{
    public static string InitialFor(string? displayName, string? fallback = null)
    {
        var text = string.IsNullOrWhiteSpace(displayName) ? fallback : displayName;
        return string.IsNullOrWhiteSpace(text) ? "?" : text.Trim()[0].ToString();
    }

    public static int HueFor(string seed)
    {
        unchecked
        {
            var hash = 23;
            foreach (var character in seed)
            {
                hash = (hash * 31) + character;
            }

            return Math.Abs(hash % 360);
        }
    }

    public static string StyleFor(CurrentUser user) => StyleFor(user.AvatarHue);

    public static string StyleFor(string seed) => StyleFor(HueFor(seed));

    public static string StyleFor(int hue)
        => $"--avatar-bg:hsl({hue}, 68%, 42%);--avatar-fg:#fff;--avatar-ring:hsl({hue}, 78%, 34%);--avatar-ring-soft:hsla({hue}, 78%, 42%, .18);";
}
