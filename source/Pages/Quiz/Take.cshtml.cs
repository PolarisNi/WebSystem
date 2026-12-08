using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 在线作答考试页面模型
/// </summary>
public sealed class QuizTakeModel(QuizService quiz) : PageModel
{
    public QuizSession? Session { get; private set; }

    public async Task<IActionResult> OnGetAsync(int attempt, int index = 0)
    {
        var open = await quiz.OpenAsync(User.ToCurrentUser()!, attempt, index);
        if (open.Submitted)
        {
            return RedirectToPage("/Quiz/Result", new { attempt });
        }

        if (open.Session is null)
        {
            return NotFound();
        }

        Session = open.Session;
        ViewData["Title"] = Session.IsPractice ? "再练错题" : Session.ModuleName;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int attempt, int index, int itemId, string? nav, int? jump, string[]? choice)
    {
        var user = User.ToCurrentUser()!;
        if (nav == "submit")
        {
            var submitted = await quiz.SubmitAsync(user, attempt, itemId, choice);
            return submitted is null ? NotFound() : RedirectToPage("/Quiz/Result", new { attempt = submitted });
        }

        await quiz.SaveAnswerAsync(user, attempt, itemId, choice);
        var next = jump is int target
            ? target
            : nav == "prev" ? index - 1 : index + 1;
        var open = await quiz.OpenAsync(user, attempt, next);
        if (open.Submitted)
        {
            return RedirectToPage("/Quiz/Result", new { attempt });
        }

        if (open.Session is null)
        {
            return NotFound();
        }

        return RedirectToPage(new { attempt, index = open.Session.Index });
    }
}
