using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 修改密码页面模型
/// </summary>
public sealed class ChangePasswordModel(AuthService authService) : PageModel
{
    [BindProperty]
    public string OldPassword { get; set; } = "";

    [BindProperty]
    public string NewPassword { get; set; } = "";

    [BindProperty]
    public string ConfirmPassword { get; set; } = "";

    public string? Message { get; private set; }
    public bool Success { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (NewPassword.Length < 6)
        {
            Message = "新密码至少需要 6 位。";
            return Page();
        }

        if (NewPassword != ConfirmPassword)
        {
            Message = "两次输入的新密码不一致。";
            return Page();
        }

        Success = await authService.ChangePasswordAsync(User.ToCurrentUser()!, OldPassword, NewPassword);
        Message = Success ? "密码已修改。" : "原密码不正确。";
        return Page();
    }
}
