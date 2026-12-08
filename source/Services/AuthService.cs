using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Data.SqlClient;
using WebSystem.Data;

namespace WebSystem.Services;

/// <summary>
/// 身份认证服务，处理账号登录校验、密码修改与安全声明构建
/// </summary>
public sealed class AuthService(AppDb db, PasswordHasher passwordHasher)
{
    public async Task<LoginAttemptResult> SignInAsync(HttpContext httpContext, string employeeNo, string password)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, UserName, DisplayName, PasswordHash, Role, CanPost, IsActive, AvatarHue
FROM Users
WHERE UserName = @UserName
""";
        command.Parameters.AddWithValue("@UserName", (employeeNo ?? "").Trim());

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return LoginAttemptResult.UserNotFound;
        }

        var userId = reader.GetInt32(0);
        var userName = reader.GetString(1);
        var displayName = reader.GetString(2);
        var role = reader.GetString(4);
        var canPost = reader.GetBoolean(5);
        var isActive = reader.GetBoolean(6);
        var avatarHue = reader.IsDBNull(7) ? Random.Shared.Next(0, 360) : reader.GetInt32(7);

        if (!isActive)
        {
            return LoginAttemptResult.Inactive;
        }

        var passwordHash = reader.GetString(3);
        if (!passwordHasher.Verify(password ?? "", passwordHash))
        {
            return LoginAttemptResult.WrongPassword;
        }

        await reader.DisposeAsync();
        await EnsureAvatarHueAsync(command, userId, avatarHue);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, userName),
            new("displayName", displayName),
            new(ClaimTypes.Role, role),
            new("canPost", canPost ? "true" : "false"),
            new("avatarHue", avatarHue.ToString())
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await httpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return LoginAttemptResult.Success;
    }

    public async Task<bool> ChangePasswordAsync(CurrentUser user, string oldPassword, string newPassword)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PasswordHash FROM Users WHERE Id = @Id AND IsActive = 1";
        command.Parameters.AddWithValue("@Id", user.Id);
        var stored = Convert.ToString(await command.ExecuteScalarAsync());
        if (string.IsNullOrWhiteSpace(stored) || !passwordHasher.Verify(oldPassword, stored))
        {
            return false;
        }

        command.CommandText = "UPDATE Users SET PasswordHash = @PasswordHash WHERE Id = @Id";
        command.Parameters.AddWithValue("@PasswordHash", passwordHasher.Hash(newPassword));
        await command.ExecuteNonQueryAsync();
        return true;
    }

    public async Task<PasswordChangeResult> ChangePasswordByEmployeeNoAsync(string employeeNo, string oldPassword, string newPassword)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, PasswordHash, IsActive FROM Users WHERE UserName = @EmployeeNo";
        command.Parameters.AddWithValue("@EmployeeNo", (employeeNo ?? "").Trim());
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return PasswordChangeResult.UserNotFound;
        }

        if (!reader.GetBoolean(2))
        {
            return PasswordChangeResult.Inactive;
        }

        var userId = reader.GetInt32(0);
        var stored = reader.GetString(1);
        if (!passwordHasher.Verify(oldPassword ?? "", stored))
        {
            return PasswordChangeResult.WrongOldPassword;
        }

        await reader.DisposeAsync();
        command.CommandText = "UPDATE Users SET PasswordHash = @PasswordHash WHERE Id = @Id";
        command.Parameters.Clear();
        command.Parameters.AddWithValue("@Id", userId);
        command.Parameters.AddWithValue("@PasswordHash", passwordHasher.Hash(newPassword ?? ""));
        await command.ExecuteNonQueryAsync();
        return PasswordChangeResult.Success;
    }

    private static async Task EnsureAvatarHueAsync(SqlCommand command, int userId, int avatarHue)
    {
        command.CommandText = "UPDATE Users SET AvatarHue = @AvatarHue WHERE Id = @Id AND AvatarHue IS NULL";
        command.Parameters.Clear();
        command.Parameters.AddWithValue("@Id", userId);
        command.Parameters.AddWithValue("@AvatarHue", avatarHue);
        await command.ExecuteNonQueryAsync();
    }
}

public enum LoginAttemptResult
{
    Success,
    UserNotFound,
    Inactive,
    WrongPassword
}

public enum PasswordChangeResult
{
    Success,
    UserNotFound,
    Inactive,
    WrongOldPassword
}
