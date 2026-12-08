using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 答题首页概览页面模型
/// </summary>
public sealed class QuizHomeModel(QuizService quiz) : PageModel
{
    public QuizHome Home { get; private set; } = new([], 1, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public async Task OnGetAsync()
    {
        ViewData["Title"] = "答题";
        Home = await quiz.GetHomeAsync(User.ToCurrentUser()!);
    }
}
