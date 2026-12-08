using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 答题成绩报告与错题解析页面模型
/// </summary>
public sealed class QuizResultModel(QuizService quiz) : PageModel
{
    public QuizResultView? Result { get; private set; }
    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(int attempt)
    {
        Result = await quiz.GetResultAsync(User.ToCurrentUser()!, attempt);
        if (Result is null)
        {
            return RedirectToPage("/Quiz/Take", new { attempt });
        }

        ViewData["Title"] = Result.IsPractice ? "再练结果" : "交卷结果";
        return Page();
    }

    public async Task<IActionResult> OnPostAgainAsync(int attempt)
    {
        var user = User.ToCurrentUser()!;
        var result = await quiz.GetResultAsync(user, attempt);
        if (result is null || result.IsPractice || result.ModuleCode is null)
        {
            return NotFound();
        }

        try
        {
            var next = await quiz.StartFormalAsync(user, result.ModuleCode);
            return RedirectToPage("/Quiz/Take", new { attempt = next });
        }
        catch (QuizException ex)
        {
            Result = result;
            Error = ex.Message;
            ViewData["Title"] = "交卷结果";
            return Page();
        }
    }

    public async Task<IActionResult> OnPostRetryAsync(int attempt)
    {
        try
        {
            var next = await quiz.RestartPracticeAsync(User.ToCurrentUser()!, attempt);
            return RedirectToPage("/Quiz/Take", new { attempt = next });
        }
        catch (QuizException ex)
        {
            Result = await quiz.GetResultAsync(User.ToCurrentUser()!, attempt);
            Error = ex.Message;
            ViewData["Title"] = "再练结果";
            return Result is null ? NotFound() : Page();
        }
    }
}
