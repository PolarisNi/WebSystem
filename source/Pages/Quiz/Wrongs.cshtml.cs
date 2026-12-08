using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 个人错题本与错题重练页面模型
/// </summary>
public sealed class QuizWrongsModel(QuizService quiz) : PageModel
{
    public QuizWrongPage PageData { get; private set; } = new(null, 0, 0, 0, 0, null, null, []);
    public string? Error { get; private set; }

    public async Task OnGetAsync(string? module)
    {
        ViewData["Title"] = "错题记录";
        PageData = await quiz.GetWrongsAsync(User.ToCurrentUser()!, module);
    }

    public async Task<IActionResult> OnPostPracticeAsync(int? questionId, string? module)
    {
        try
        {
            var attempt = await quiz.StartPracticeAsync(User.ToCurrentUser()!, questionId, string.IsNullOrWhiteSpace(module) ? null : module);
            return RedirectToPage("/Quiz/Take", new { attempt });
        }
        catch (QuizException ex)
        {
            Error = ex.Message;
            ViewData["Title"] = "错题记录";
            PageData = await quiz.GetWrongsAsync(User.ToCurrentUser()!, module);
            return Page();
        }
    }
}
