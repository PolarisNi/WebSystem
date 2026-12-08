using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using WebSystem.Services;

namespace WebSystem.Pages;

[Authorize]
/// <summary>
/// 题目上传、预览入库与题库浏览页面模型
/// </summary>
public sealed class QuizUploadModel(QuizService quiz) : PageModel
{
    public QuizUploadState State { get; private set; } = new(
        false,
        null,
        [],
        [],
        [],
        new QuizBankPage([], 0, 1, QuizService.BankPageSize, 1, null, null),
        []);
    public string Tab { get; private set; } = "bank";
    public string? Notice { get; private set; }
    public string? Error { get; private set; }
    public int? ViewId { get; private set; }
    public int? EditId { get; private set; }
    public int? RejectId { get; private set; }
    public string? TypeFilter { get; private set; }
    public string? ModuleFilter { get; private set; }
    public int PageNumber { get; private set; } = 1;
    public int PreviewPage { get; private set; } = 1;
    public int PreviewTotalPages { get; private set; } = 1;
    public IReadOnlyList<QuizPreviewRowView> PreviewPageItems { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(
        string? tab,
        int? view,
        int? edit,
        int? reject,
        string? notice,
        string? type,
        string? module,
        int page = 1,
        int previewPage = 1)
    {
        var user = User.ToCurrentUser()!;
        if (user.IsAdmin && (tab is "review" || reject is not null))
        {
            return RedirectToPage("/Admin", new { tab = "review", reject, notice });
        }

        if (user.IsAdmin && tab is "paper" or "quiz")
        {
            return RedirectToPage("/Admin", new { tab = "quiz", notice });
        }

        await LoadAsync(tab, view, edit, reject, notice, type, module, page, previewPage);
        return Page();
    }

    public IActionResult OnGetTemplate()
    {
        var bytes = quiz.BuildTemplate();
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "题目模板.xlsx");
    }

    public async Task<IActionResult> OnPostPreviewAsync(IFormFile? excel, List<IFormFile>? images)
    {
        var user = User.ToCurrentUser()!;
        if (excel is null || excel.Length == 0)
        {
            return await FailAsync(user.IsAdmin ? "bank" : null, "请选择 Excel 文件。");
        }

        try
        {
            await using var excelStream = excel.OpenReadStream();
            var files = new List<QuizUploadFile>();
            var streams = new List<Stream>();
            try
            {
                foreach (var image in images ?? [])
                {
                    var stream = image.OpenReadStream();
                    streams.Add(stream);
                    files.Add(new QuizUploadFile(image.FileName, stream));
                }

                await quiz.PreviewAsync(user, new QuizUploadFile(excel.FileName, excelStream), files);
            }
            finally
            {
                foreach (var stream in streams)
                {
                    await stream.DisposeAsync();
                }
            }
        }
        catch (QuizException ex)
        {
            return await FailAsync(user.IsAdmin ? "bank" : null, ex.Message);
        }

        return RedirectToPage(new { tab = user.IsAdmin ? "bank" : null, notice = "预览已更新。" });
    }

    public async Task<IActionResult> OnPostCommitAsync()
    {
        var user = User.ToCurrentUser()!;
        try
        {
            var message = await quiz.CommitPreviewAsync(user);
            return RedirectToPage(new { tab = user.IsAdmin ? "bank" : null, notice = message });
        }
        catch (QuizException ex)
        {
            return await FailAsync(user.IsAdmin ? "bank" : null, ex.Message);
        }
    }

    public async Task<IActionResult> OnPostApproveAsync(int submissionId)
    {
        try
        {
            await quiz.ApproveAsync(User.ToCurrentUser()!, submissionId);
            return RedirectToPage("/Admin", new { tab = "review", notice = "已通过，题目进入题库并默认上架。" });
        }
        catch (QuizException ex)
        {
            return RedirectToPage("/Admin", new { tab = "review", notice = ex.Message });
        }
    }

    public async Task<IActionResult> OnPostRejectAsync(int submissionId, string? reason)
    {
        try
        {
            await quiz.RejectAsync(User.ToCurrentUser()!, submissionId, reason);
            return RedirectToPage("/Admin", new { tab = "review", notice = "已驳回。" });
        }
        catch (QuizException ex)
        {
            return RedirectToPage("/Admin", new { tab = "review", reject = submissionId, notice = ex.Message });
        }
    }

    public async Task<IActionResult> OnPostResubmitAsync(int submissionId, string? module, string? type, string? stem, string? answer, string? score, string? explanation, string? clearImage, IFormFile? image,
        string? optA, string? optB, string? optC, string? optD, string? optE, string? optF, string? code)
    {
        var cells = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["题目编号"] = code ?? "",
            ["模块"] = module ?? "",
            ["题型"] = type ?? "",
            ["题干"] = stem ?? "",
            ["选项A"] = optA ?? "",
            ["选项B"] = optB ?? "",
            ["选项C"] = optC ?? "",
            ["选项D"] = optD ?? "",
            ["选项E"] = optE ?? "",
            ["选项F"] = optF ?? "",
            ["答案"] = answer ?? "",
            ["分值"] = score ?? "",
            ["解析"] = explanation ?? "",
            ["配图"] = ""
        };
        try
        {
            QuizUploadFile? upload = null;
            if (image is not null && image.Length > 0)
            {
                await using var stream = image.OpenReadStream();
                await using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                buffer.Position = 0;
                upload = new QuizUploadFile(image.FileName, buffer);
                await quiz.ResubmitAsync(User.ToCurrentUser()!, submissionId, cells, upload, clearImage == "true");
            }
            else
            {
                await quiz.ResubmitAsync(User.ToCurrentUser()!, submissionId, cells, null, clearImage == "true");
            }

            return RedirectToPage(new { notice = "已重新提交审核。" });
        }
        catch (QuizException ex)
        {
            return await FailAsync(null, ex.Message, edit: submissionId);
        }
    }

    public async Task<IActionResult> OnPostPublishAsync(int questionId, bool published, string? type, string? module, int page = 1, int previewPage = 1)
    {
        try
        {
            await quiz.SetPublishedAsync(User.ToCurrentUser()!, questionId, published);
            return RedirectToPage(new { tab = "bank", type, module, page, previewPage, notice = published ? "已上架。" : "已下架。" });
        }
        catch (QuizException ex)
        {
            return await FailAsync("bank", ex.Message, type: type, module: module, page: page, previewPage: previewPage);
        }
    }

    private async Task<IActionResult> FailAsync(string? tab, string error, int? edit = null, int? reject = null, string? type = null, string? module = null, int page = 1, int previewPage = 1)
    {
        Error = error;
        await LoadAsync(tab, null, edit, reject, null, type, module, page, previewPage);
        return Page();
    }

    private async Task LoadAsync(
        string? tab,
        int? view,
        int? edit,
        int? reject,
        string? notice,
        string? type = null,
        string? module = null,
        int page = 1,
        int previewPage = 1)
    {
        var user = User.ToCurrentUser()!;
        State = await quiz.GetUploadAsync(user, type, module, page);
        Tab = user.IsAdmin && tab != "user" ? "bank" : "user";
        ViewId = view;
        EditId = edit;
        RejectId = reject;
        Notice = notice;
        TypeFilter = State.Bank.QuestionType;
        ModuleFilter = State.Bank.ModuleCode;
        PageNumber = State.Bank.Page;
        PreviewTotalPages = Math.Max(1, (int)Math.Ceiling(State.Preview.Count / (double)QuizService.PreviewPageSize));
        PreviewPage = Math.Clamp(previewPage, 1, PreviewTotalPages);
        PreviewPageItems = State.Preview
            .Skip((PreviewPage - 1) * QuizService.PreviewPageSize)
            .Take(QuizService.PreviewPageSize)
            .ToList();
        ViewData["Title"] = "上传题目";
    }
}
