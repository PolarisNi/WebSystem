using System.Text;
using WebSystem.Data;
using WebSystem.Services;

namespace WebSystem.Tests;

public sealed class QuizRulesTests
{
    [Fact]
    public void MultipleChoiceScoresOnlyWhenTheSetMatchesExactly()
    {
        Assert.Equal(5, QuizRules.Award(["A", "C"], ["C", "A"], 5));
        Assert.Equal(5, QuizRules.Award(["A", "C"], ["AC"], 5));
        Assert.Equal(0, QuizRules.Award(["A", "C"], ["A", "C", "D"], 5));
        Assert.Equal(0, QuizRules.Award(["A", "C"], ["A"], 5));
        Assert.Equal(0, QuizRules.Award(["A", "C"], [], 5));
        Assert.Equal(4, QuizRules.Award(["B"], ["B"], 4));
        Assert.Equal(0, QuizRules.Award(["A"], ["B"], 4));
        Assert.Equal(3, QuizRules.Award(["正确"], ["对"], 3));
        Assert.Equal(3, QuizRules.Award(["错误"], ["否"], 3));
        Assert.Equal(2, QuizRules.Award(["F"], ["F"], 2));
        Assert.Equal(0, QuizRules.Award(["A"], ["A"], 0));
    }

    [Fact]
    public void RankingUsesHistoricalHighsAndCountsUnansweredModulesAsZero()
    {
        var early = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
        var late = early.AddDays(3);
        var people = new[]
        {
            new RankInput(1, "000012", "张伟", 200, 86, 0, 72, early, null, late),
            new RankInput(2, "000018", "李芳", 320, 90, 96, 90, late, early, early),
            new RankInput(3, "000099", "未作答", 20, 0, 0, 0, null, null, null)
        };

        var total = QuizRules.Rank(people, "total");
        Assert.Equal([2, 1, 3], total.Select(row => row.UserId).ToArray());
        Assert.Equal(276, total[0].Score);
        Assert.Equal(0, total[0].Gap);
        Assert.Equal(158, total[1].Score);
        Assert.Equal(118, total[1].Gap);
        Assert.Equal(0, total[2].Score);
        Assert.Equal(158, total[2].Gap);

        var tied = QuizRules.Rank(
        [
            new RankInput(8, "a", "后到", 1, 40, 0, 0, late, null, null),
            new RankInput(4, "b", "先到", 1, 40, 0, 0, early, null, null)
        ], QuizRules.Vision);
        Assert.Equal(4, tied[0].UserId);
        Assert.Equal(1, tied[0].Rank);
        Assert.Equal(2, tied[1].Rank);
        Assert.Equal(0, tied[1].Gap);
        Assert.Equal(40, tied[1].Score);
        Assert.Equal(0, tied[1].Programming);
    }

    [Fact]
    public void WrongBookChangesOnlyForFormalAttempts()
    {
        Assert.Equal(WrongBookChange.None, QuizRules.WrongBookChangeFor(isPractice: true, correct: true));
        Assert.Equal(WrongBookChange.None, QuizRules.WrongBookChangeFor(isPractice: true, correct: false));
        Assert.Equal(WrongBookChange.Remove, QuizRules.WrongBookChangeFor(isPractice: false, correct: true));
        Assert.Equal(WrongBookChange.Upsert, QuizRules.WrongBookChangeFor(isPractice: false, correct: false));
    }

    [Fact]
    public void ImportPlanRejectsUserEditsAndLetsAdminUpdateByCode()
    {
        var blocked = QuizRules.PlanImport(false, "VA-016", true);
        Assert.Equal("reject", blocked.Action);
        Assert.Equal("不能修改已上架或他人的题目", blocked.Error);
        Assert.Equal("update", QuizRules.PlanImport(true, "VA-016", true).Action);
        Assert.Equal("insert", QuizRules.PlanImport(false, null, false).Action);
        Assert.Equal("insert", QuizRules.PlanImport(false, "NEW-1", false).Action);
        Assert.Equal("insert", QuizRules.PlanImport(true, null, false).Action);
    }

    [Fact]
    public void ExcelRejectsBadScoresAndKeepsOptionalImages()
    {
        Assert.False(QuizExcel.TryParse(Row(score: "0"), out _, out var zero));
        Assert.Equal("分值须为正数", zero);
        Assert.False(QuizExcel.TryParse(Row(score: "-2"), out _, out var negative));
        Assert.Equal("分值须为正数", negative);

        Assert.True(QuizExcel.TryParse(Row(score: "5.0", image: "board.png"), out var withImage, out _));
        Assert.Equal(5, withImage!.Score);
        Assert.Equal("board.png", withImage.ImageFileName);
        Assert.False(withImage.ClearImage);

        Assert.True(QuizExcel.TryParse(Row(score: "3", image: "无"), out var cleared, out _));
        Assert.Null(cleared!.ImageFileName);
        Assert.True(cleared.ClearImage);

        using var stream = new MemoryStream(QuizExcel.BuildTemplate());
        var rows = QuizExcel.Read(stream);
        Assert.Empty(rows);

        var service = ReadRepoFile("source", "Services", "QuizService.Bank.cs");
        Assert.Contains("找不到配图", service);
        Assert.Contains("题目编号在本次文件中重复", service);
    }

    [Fact]
    public void ConfirmedPagesFollowTheRevisedSamples()
    {
        var home = ReadRepoFile("source", "Pages", "Quiz", "Index.cshtml");
        var modules = ReadRepoFile("source", "Pages", "Quiz", "Modules.cshtml");
        var take = ReadRepoFile("source", "Pages", "Quiz", "Take.cshtml");
        var result = ReadRepoFile("source", "Pages", "Quiz", "Result.cshtml");
        var board = ReadRepoFile("source", "Pages", "Quiz", "Leaderboard.cshtml");
        var wrongs = ReadRepoFile("source", "Pages", "Quiz", "Wrongs.cshtml");
        var upload = ReadRepoFile("source", "Pages", "Quiz", "Upload.cshtml");
        var uploadCode = ReadRepoFile("source", "Pages", "Quiz", "Upload.cshtml.cs");
        var script = ReadRepoFile("source", "wwwroot", "js", "quiz.js");
        var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");

        Assert.Contains("entry-card-head", home);
        Assert.Contains("<h1>答题</h1>", home);
        Assert.Contains("尚未作答", home);
        Assert.Contains("已是第一", home);
        Assert.DoesNotContain("全员可交题", home);
        Assert.DoesNotContain("组卷仅管理员", home);
        Assert.DoesNotContain("UI 样例", home);
        Assert.DoesNotContain("mock-banner", home);
        Assert.DoesNotContain("<p>", home[..home.IndexOf("quiz-foot", StringComparison.Ordinal)]);

        Assert.Contains("asp-page=\"/Quiz/Index\">返回</a>", modules);
        Assert.Contains("asp-page=\"/Quiz/Leaderboard\">查看排名</a>", modules);
        Assert.Contains("混合答题", modules);

        Assert.Contains("!session.IsPractice && session.DeadlineAt", take);
        Assert.Contains("再练中", take);
        Assert.Contains("本次再练不计排名", take);
        Assert.Contains("不计排名", take);
        Assert.Contains("quiz-nav-strip", take);
        Assert.Contains("data-quiz-modal", take);
        Assert.Contains("data-quiz-confirm-skip", take);
        Assert.Contains("data-quiz-confirm-submit", take);
        Assert.Contains("data-answered-count", take);
        Assert.Contains("name=\"jump\"", take);
        Assert.True(take.IndexOf("!session.IsPractice", StringComparison.Ordinal) < take.IndexOf("data-quiz-deadline", StringComparison.Ordinal));
        Assert.Contains("if (!timer || !form)", script);
        Assert.Contains("data-quiz-modal", script);
        Assert.Contains("openModal", script);
        Assert.DoesNotContain("http", script);

        Assert.Contains("foreach (var item in result.Items)", result);
        Assert.Contains("不计排名", result);
        Assert.Contains("再练一次", result);
        Assert.Contains("返回错题记录", result);
        Assert.Contains("不影响排行榜", result);

        Assert.Contains("foreach (var row in board.Rows)", board);
        Assert.DoesNotContain("Skip(3)", board);
        Assert.Contains("podium-card", board);
        Assert.Contains("我的排名", board);
        Assert.Contains("~/lib/gsap/gsap.min.js", board);
        Assert.Contains("~/lib/countup/countUp.umd.js", board);
        Assert.Contains("separator: \"\"", board);
        Assert.DoesNotContain("cdn.", board);
        Assert.DoesNotContain("开发时分数滚动", board);
        Assert.Contains("可重复作答，排名只取历史最高分。未作答的模块按 0 分计入总榜。", board);

        Assert.Contains("再练错题", wrongs);
        Assert.Contains("再练这题", wrongs);
        Assert.Contains("只看自己的错题", wrongs);
        Assert.Contains("foreach (var item in data.Items)", wrongs);

        Assert.Contains("普通用户视角", upload);
        Assert.DoesNotContain("管理员视角", upload);
        Assert.Contains("不能用编号改已上架或他人的题", upload);
        Assert.Contains("管理员预览通过后直接写入题库", upload);
        Assert.Contains("去审核", upload);
        Assert.Contains("返回入口", upload);
        Assert.Contains("尚未上传文件", upload);
        Assert.Contains("确认写入", upload);
        Assert.Contains("name=\"type\"", upload);
        Assert.Contains("name=\"module\"", upload);
        Assert.Contains("bank-pagination", upload);
        Assert.Contains("data-quiz-upload-form", upload);
        Assert.Contains("data-quiz-dropzone", upload);
        Assert.Contains("data-quiz-drop-window", upload);
        Assert.Contains("将 .xlsx 模板或题目配图拖入此窗口", upload);
        Assert.Contains("data-quiz-images-input", upload);
        Assert.Contains("选择配图（可选）", upload);
        Assert.Contains("上传并预览", upload);
        Assert.DoesNotContain("data-excel-autosubmit", upload);
        Assert.DoesNotContain("待审核队列", upload);
        Assert.DoesNotContain("asp-page=\"/Quiz/Upload\" asp-route-tab=\"review\"", upload);
        Assert.DoesNotContain("asp-page=\"/Quiz/Upload\" asp-route-tab=\"paper\"", upload);
        Assert.DoesNotContain("保存组卷设置", upload);
        Assert.DoesNotContain("题库管理", upload);
        Assert.DoesNotContain("UI 样例", upload);
        Assert.Contains("tab = \"quiz\"", uploadCode);

        var siteJs = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var quizCss = ReadRepoFile("source", "wwwroot", "css", "quiz.css");
        Assert.Contains("data-quiz-upload-form", siteJs);
        Assert.Contains("data-quiz-drop-window", siteJs);
        Assert.Contains("DataTransfer", siteJs);
        Assert.Contains("URL.createObjectURL", siteJs);
        Assert.Contains("quiz-upload-dropzone", quizCss);
        Assert.Contains("quiz-drop-window", quizCss);
        Assert.Contains("quiz-chip-thumb", quizCss);
        Assert.Contains("quiz-canvas", home);
        Assert.Contains("quiz-exam-layout", take);
        Assert.Contains("data-quiz-progress-fill", take);
        Assert.Contains("data-result-filter-bar", result);
        Assert.Contains("wrong-filter-card", wrongs);
        Assert.Contains(".quiz-exam-layout", quizCss);
        Assert.Contains(".score-ring-box", quizCss);

        Assert.Contains("答题", layout);
        Assert.Contains("isQuiz", layout);
        Assert.Contains("~/css/quiz.css", layout);
        Assert.Contains("~/css/admin-perm.css", layout);
        Assert.DoesNotContain("cdn.jsdelivr.net", layout);

        var admin = ReadRepoFile("source", "Pages", "Admin.cshtml");
        Assert.Contains("perm-tab", admin);
        Assert.Contains("account-cards", admin);
        Assert.Contains("role-option", admin);
        Assert.Contains("普通用户", admin);
        Assert.Contains("进入论坛管理", admin);
        Assert.Contains("确认驳回", admin);
        Assert.Contains("驳回必须填写原因", admin);
        Assert.Contains("题目审核", admin);
        Assert.Contains("答题管理", admin);
        Assert.Contains("asp-route-tab=\"quiz\"", admin);
        Assert.Contains("asp-page-handler=\"SavePaper\"", admin);
        Assert.Contains("全部出完", admin);
        Assert.Contains("保存答题设置", admin);
        Assert.DoesNotContain("data-open-box@", admin);
        Assert.DoesNotContain("data-draw@", admin);
        Assert.Contains("data-open-box", admin);
        Assert.Contains("checked=\"@module.IsOpen\"", admin);
        Assert.Contains("hidden=\"@(!sample)\"", admin);
        Assert.Contains("表格授权", admin);
        Assert.Contains("公告栏", admin);
        Assert.DoesNotContain("李芳", admin);
        Assert.DoesNotContain("UI 样例", admin);
        Assert.DoesNotContain("mock-banner", admin);
        Assert.DoesNotContain("取消", admin[admin.IndexOf("题目审核", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void OptionsStayInAbcdOrderAndMixedModuleDrawsFiftyAcrossSubjects()
    {
        var ordered = QuizRules.OrderChoices(
        [
            new QuizChoice("C", "丙", false),
            new QuizChoice("A", "甲", true),
            new QuizChoice("D", "丁", false),
            new QuizChoice("B", "乙", false)
        ]);
        Assert.Equal(["A", "B", "C", "D"], ordered.Select(choice => choice.Key).ToArray());

        Assert.True(QuizRules.IsExamModule(QuizRules.Mixed));
        Assert.False(QuizRules.IsModule(QuizRules.Mixed));
        Assert.Equal("混合答题", QuizRules.ModuleName(QuizRules.Mixed));
        Assert.Equal("模块四", QuizRules.OrdinalName(4));
        Assert.Equal(15, QuizService.BankPageSize);
        Assert.Equal(15, QuizService.PreviewPageSize);

        var upload = ReadRepoFile("source", "Pages", "Quiz", "Upload.cshtml");
        Assert.Contains("asp-route-previewPage", upload);
        Assert.Contains("预览结果分页", upload);

        var service = ReadRepoFile("source", "Services", "QuizService.cs");
        Assert.DoesNotContain("ShuffleOptions", service);
        Assert.Contains("OrderOptions", service);
        Assert.Contains("ReadAllPublishedAsync", service);
        Assert.Contains("ModuleAttemptScores", service);
    }

    [Fact]
    public void QuizSchemaIsEmbeddedAndCopiedForManualUpgrade()
    {
        var source = ReadRepoFile("source", "Data", "QuizSchema.sql");
        Assert.Equal(source, ReadRepoFile("database", "04_AddQuiz.sql"));
        Assert.Equal(source, ReadRepoFile("source", "deployment", "04_AddQuiz.sql"));
        Assert.Equal(source, QuizSchema.Sql);
        Assert.Contains("QuizModules", source);
        Assert.Contains("QuizQuestions", source);
        Assert.Contains("QuizOptions", source);
        Assert.Contains("QuizSubmissions", source);
        Assert.Contains("QuizAttempts", source);
        Assert.Contains("QuizAttemptItems", source);
        Assert.Contains("QuizWrongItems", source);
        Assert.Contains("N'vision'", source);
        Assert.Contains("N'programming'", source);
        Assert.Contains("N'hardware'", source);
        Assert.Contains("N'mixed'", source);
        Assert.Contains("N'混合答题'", source);
        Assert.Contains("50, 60", source);
        Assert.Contains("ALTER TABLE QuizAttempts ALTER COLUMN SubmittedAt datetime2 NULL", source);
        Assert.Contains("DROP CONSTRAINT", source);
        Assert.Contains("SubmittedAt, Score", ReadRepoFile("source", "Services", "QuizService.cs"));
        Assert.DoesNotContain("000012", source);
        Assert.DoesNotContain("Password", source);

        var notes = ReadRepoFile("docs", "upgrade-notes.md");
        Assert.Contains("04_AddQuiz.sql", notes);
        Assert.Contains("QuizWrongItems", notes);
        Assert.DoesNotContain("Password=", notes);
        Assert.Contains("wwwroot/lib/gsap/gsap.min.js", notes);
        Assert.Contains("wwwroot/lib/countup/countUp.umd.js", notes);
    }

    private static Dictionary<string, string> Row(string score, string image = "") => new()
    {
        ["题目编号"] = "",
        ["模块"] = "视觉算法",
        ["题型"] = "单选",
        ["题干"] = "样例题干",
        ["选项A"] = "甲",
        ["选项B"] = "乙",
        ["答案"] = "A",
        ["分值"] = score,
        ["解析"] = "",
        ["配图"] = image
    };

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
