using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 答题排行榜页面模型
/// </summary>
public sealed class QuizLeaderboardModel(QuizService quiz) : PageModel
{
    public QuizBoard Board { get; private set; } = new(QuizRules.Total, [], new QuizRankView(1, 0, "", "", 0, 0, 0, 0, 0, 0, null, true), 0, 0, 0);

    public async Task OnGetAsync(string? board)
    {
        ViewData["Title"] = "答题排名";
        Board = await quiz.GetBoardAsync(User.ToCurrentUser()!, board);
    }
}
