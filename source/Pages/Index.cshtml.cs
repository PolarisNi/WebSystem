using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 首页入口重定向页面模型
/// </summary>
public sealed class IndexModel : PageModel
{
    public IActionResult OnGet()
    {
        return RedirectToPage("/Posts");
    }
}
