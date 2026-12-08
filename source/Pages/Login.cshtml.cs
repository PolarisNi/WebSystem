using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

/// <summary>
/// 账号登录、登出与改密入口页面模型
/// </summary>
public sealed class LoginModel(AuthService authService, OnlinePresenceService presenceService) : PageModel
{
    [BindProperty]
    public string UserName { get; set; } = "";

    [BindProperty]
    public string Password { get; set; } = "";

    [BindProperty]
    public string ChangeEmployeeNo { get; set; } = "";

    [BindProperty]
    public string OldPassword { get; set; } = "";

    [BindProperty]
    public string NewPassword { get; set; } = "";

    [BindProperty]
    public string ConfirmPassword { get; set; } = "";

    public string? ErrorMessage { get; private set; }
    public string? PasswordMessage { get; private set; }
    public bool PasswordChanged { get; private set; }

    public IActionResult OnGet()
    {
        DisableLoginPageCache();

        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToPage("/Posts");
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        DisableLoginPageCache();

        var result = await authService.SignInAsync(HttpContext, UserName, Password);
        if (result == LoginAttemptResult.Success)
        {
            return RedirectToPage("/Posts");
        }

        ErrorMessage = result switch
        {
            LoginAttemptResult.UserNotFound => "登录失败：该工号不存在，请确认工号是否已在数据库中添加。",
            LoginAttemptResult.Inactive => "登录失败：该账号已停用，请联系管理员启用账号。",
            LoginAttemptResult.WrongPassword => "登录失败：密码不正确，请确认是否已使用最新密码。",
            _ => "登录失败：请检查工号和密码。"
        };
        return Page();
    }

    public async Task<IActionResult> OnPostChangePasswordAsync()
    {
        DisableLoginPageCache();

        ChangeEmployeeNo = (ChangeEmployeeNo ?? "").Trim();
        OldPassword ??= "";
        NewPassword ??= "";
        ConfirmPassword ??= "";

        if (string.IsNullOrWhiteSpace(ChangeEmployeeNo))
        {
            PasswordMessage = "请先输入需要修改密码的工号。";
            return Page();
        }

        if (NewPassword.Length < 6)
        {
            PasswordMessage = "新密码最低为 6 位。";
            return Page();
        }

        if (NewPassword != ConfirmPassword)
        {
            PasswordMessage = "两次输入的新密码不一致。";
            return Page();
        }

        var result = await authService.ChangePasswordByEmployeeNoAsync(ChangeEmployeeNo, OldPassword, NewPassword);
        PasswordChanged = result == PasswordChangeResult.Success;
        PasswordMessage = result switch
        {
            PasswordChangeResult.Success => "密码已修改成功，请使用新密码登录。",
            PasswordChangeResult.UserNotFound => "修改失败：该工号不存在，请确认工号是否正确。",
            PasswordChangeResult.Inactive => "修改失败：该账号已停用，请联系管理员。",
            PasswordChangeResult.WrongOldPassword => "修改失败：旧密码不正确，密码未被修改。",
            _ => "修改失败：请检查工号和旧密码。"
        };

        if (PasswordChanged)
        {
            UserName = ChangeEmployeeNo;
            Password = "";
        }

        return Page();
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        presenceService.Remove(User.ToCurrentUser());
        await HttpContext.SignOutAsync();
        return RedirectToPage("/Login");
    }

    private void DisableLoginPageCache()
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
        Response.Headers.Pragma = "no-cache";
        Response.Headers.Expires = "0";
    }
}
