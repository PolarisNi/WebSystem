using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 答题模块选择与开卷页面模型
/// </summary>
public sealed class QuizModulesModel(QuizService quiz) : PageModel
{
    public IReadOnlyList<QuizModuleCard> Modules { get; private set; } = [];
    public string? Error { get; private set; }

    public async Task OnGetAsync()
    {
        ViewData["Title"] = "答题";
        Modules = await quiz.GetModulesAsync(User.ToCurrentUser()!);
    }

    public async Task<IActionResult> OnPostStartAsync(string module)
    {
        var user = User.ToCurrentUser()!;
        try
        {
            var attempt = await quiz.StartFormalAsync(user, module);
            return RedirectToPage("/Quiz/Take", new { attempt });
        }
        catch (QuizException ex)
        {
            Error = ex.Message;
            ViewData["Title"] = "答题";
            Modules = await quiz.GetModulesAsync(user);
            return Page();
        }
    }
}
