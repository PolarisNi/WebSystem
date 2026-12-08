namespace WebSystem.Services;

/// <summary>
/// 答题业务规则校验、分值计算与题型常量定义
/// </summary>
public sealed class QuizException(string message) : Exception(message);

public sealed record QuizChoice(string Key, string Body, bool Correct);

public sealed record QuizOptionDraft(string Key, string Body, bool IsCorrect);

public sealed record QuizDraft(
    string? QuestionCode,
    string ModuleCode,
    string QuestionType,
    string Stem,
    int Score,
    string Explanation,
    string? ImageFileName,
    bool ClearImage,
    IReadOnlyList<QuizOptionDraft> Options);

public sealed record ImportRowPlan(string Action, string? Error);

public sealed record RankInput(
    int UserId,
    string UserName,
    string DisplayName,
    int AvatarHue,
    int Vision,
    int Programming,
    int Hardware,
    DateTime? VisionAt,
    DateTime? ProgrammingAt,
    DateTime? HardwareAt);

public sealed record RankRow(
    int Rank,
    int UserId,
    string UserName,
    string DisplayName,
    int AvatarHue,
    int Score,
    int Vision,
    int Programming,
    int Hardware,
    int Gap,
    DateTime? AchievedAt);

public enum WrongBookChange
{
    None,
    Upsert,
    Remove
}

public static class QuizRules
{
    public const string Vision = "vision";
    public const string Programming = "programming";
    public const string Hardware = "hardware";
    public const string Mixed = "mixed";
    public const string Total = "total";

    public static readonly IReadOnlyList<(string Code, string Name, int Sort)> Modules =
    [
        (Vision, "视觉算法", 1),
        (Programming, "编程语言", 2),
        (Hardware, "硬件知识", 3)
    ];

    public static readonly IReadOnlyList<(string Code, string Name, int Sort)> ExamModules =
    [
        (Vision, "视觉算法", 1),
        (Programming, "编程语言", 2),
        (Hardware, "硬件知识", 3),
        (Mixed, "混合答题", 4)
    ];

    public static bool IsModule(string? code) => Modules.Any(module => module.Code == code);

    public static bool IsExamModule(string? code) => ExamModules.Any(module => module.Code == code);

    public static bool IsMixed(string? code) => string.Equals(code, Mixed, StringComparison.Ordinal);

    public static string ModuleName(string? code)
        => ExamModules.FirstOrDefault(module => module.Code == code).Name ?? "";

    public static string ShortName(string? code) => code switch
    {
        Vision => "视觉",
        Programming => "编程",
        Hardware => "硬件",
        Mixed => "混合",
        _ => ""
    };

    public static string OrdinalName(int sort) => sort switch
    {
        1 => "模块一",
        2 => "模块二",
        3 => "模块三",
        4 => "模块四",
        _ => "模块"
    };

    public static List<QuizChoice> OrderChoices(IEnumerable<QuizChoice> choices)
        => choices.OrderBy(choice => choice.Key, StringComparer.OrdinalIgnoreCase).ToList();

    public static string? ModuleCodeFor(string? name)
    {
        var text = (name ?? "").Trim();
        if (text.Length == 0)
        {
            return null;
        }

        foreach (var module in Modules)
        {
            if (module.Code.Equals(text, StringComparison.OrdinalIgnoreCase) || module.Name == text)
            {
                return module.Code;
            }
        }

        return text switch
        {
            "视觉" => Vision,
            "编程" => Programming,
            "硬件" => Hardware,
            _ => null
        };
    }

    public static string? QuestionTypeFor(string? text) => (text ?? "").Trim() switch
    {
        "单选" or "single" => "single",
        "多选" or "multiple" => "multiple",
        "判断" or "judge" => "judge",
        _ => null
    };

    public static string TypeName(string? type) => type switch
    {
        "single" => "单选",
        "multiple" => "多选",
        "judge" => "判断",
        _ => ""
    };

    public static string TypeHint(string? type) => type switch
    {
        "multiple" => "多选题，须全部选对才得分",
        "judge" => "判断题，选对得分",
        _ => "单选题，选对得分"
    };

    public static string DrawLabel(string? mode, int count)
        => string.Equals(mode, "sample", StringComparison.OrdinalIgnoreCase)
            ? $"抽 {Math.Max(count, 0)} 题"
            : "全部出完";

    public static int Award(IEnumerable<string>? correctKeys, IEnumerable<string>? selectedKeys, int points)
    {
        var correct = NormalizeKeys(correctKeys);
        var selected = NormalizeKeys(selectedKeys);
        if (points <= 0 || correct.Count == 0 || selected.Count == 0)
        {
            return 0;
        }

        return correct.SetEquals(selected) ? points : 0;
    }

    public static HashSet<string> NormalizeKeys(IEnumerable<string>? keys)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (keys is null)
        {
            return set;
        }

        foreach (var key in keys)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            foreach (var part in key.Split([',', '，', '、', ';', '；', ' ', '|', '/', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                AddToken(set, part);
            }
        }

        return set;
    }

    public static string JoinKeys(IEnumerable<string>? keys)
        => string.Join(",", NormalizeKeys(keys).OrderBy(key => key, StringComparer.Ordinal));

    public static ImportRowPlan PlanImport(bool isAdmin, string? questionCode, bool codeExists)
    {
        if (!isAdmin && codeExists)
        {
            return new ImportRowPlan("reject", "不能修改已上架或他人的题目");
        }

        if (isAdmin && codeExists)
        {
            return new ImportRowPlan("update", null);
        }

        return new ImportRowPlan("insert", null);
    }

    public static WrongBookChange WrongBookChangeFor(bool isPractice, bool correct)
    {
        if (isPractice)
        {
            return WrongBookChange.None;
        }

        return correct ? WrongBookChange.Remove : WrongBookChange.Upsert;
    }

    public static IReadOnlyList<RankRow> Rank(IEnumerable<RankInput> people, string? board)
    {
        var module = string.IsNullOrWhiteSpace(board) || board == Total ? null : board;
        var rows = people.Select(person =>
        {
            int score;
            DateTime? achieved;
            if (module is null)
            {
                score = person.Vision + person.Programming + person.Hardware;
                achieved = Latest(person.VisionAt, person.ProgrammingAt, person.HardwareAt);
            }
            else
            {
                (score, achieved) = module switch
                {
                    Vision => (person.Vision, person.VisionAt),
                    Programming => (person.Programming, person.ProgrammingAt),
                    Hardware => (person.Hardware, person.HardwareAt),
                    _ => (0, null)
                };
            }

            return new { person, score, achieved };
        })
        .OrderByDescending(row => row.score)
        .ThenBy(row => row.achieved ?? DateTime.MaxValue)
        .ThenBy(row => row.person.UserId)
        .ToList();

        var ranked = new List<RankRow>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var gap = index == 0 ? 0 : rows[index - 1].score - rows[index].score;
            var person = rows[index].person;
            ranked.Add(new RankRow(
                index + 1,
                person.UserId,
                person.UserName,
                person.DisplayName,
                person.AvatarHue,
                rows[index].score,
                person.Vision,
                person.Programming,
                person.Hardware,
                gap,
                rows[index].achieved));
        }

        return ranked;
    }

    public static string DescribeAnswer(string? questionType, IReadOnlyList<QuizChoice> options, IEnumerable<string>? keys)
    {
        var selected = NormalizeKeys(keys);
        var chosen = options.Where(option => selected.Contains(option.Key)).OrderBy(option => option.Key, StringComparer.Ordinal).ToList();
        if (chosen.Count == 0)
        {
            return "未作答";
        }

        if (questionType == "judge")
        {
            return string.Join("、", chosen.Select(option => option.Body));
        }

        if (questionType == "single")
        {
            return $"{chosen[0].Key}. {chosen[0].Body}";
        }

        return string.Join("、", chosen.Select(option => option.Key));
    }

    public static string FormatDuration(DateTime startedAt, DateTime submittedAt)
    {
        var span = submittedAt - startedAt;
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        var total = (int)Math.Floor(span.TotalSeconds);
        var minutes = total / 60;
        var seconds = total % 60;
        return minutes <= 0 ? $"{seconds} 秒" : $"{minutes} 分 {seconds} 秒";
    }

    public static string Clip(string? text, int length)
    {
        var value = (text ?? "").Trim();
        return value.Length <= length ? value : value[..length] + "…";
    }

    public static string SubmissionStatus(string status, bool? published) => status switch
    {
        "pending" => "待审核",
        "rejected" => "已驳回",
        "approved" when published == false => "已通过 · 已下架",
        "approved" => "已通过 · 已上架",
        _ => status
    };

    public static IReadOnlyList<T> Shuffle<T>(IEnumerable<T> source)
    {
        var list = source.ToList();
        for (var index = list.Count - 1; index > 0; index--)
        {
            var swap = Random.Shared.Next(index + 1);
            (list[index], list[swap]) = (list[swap], list[index]);
        }

        return list;
    }

    private static void AddToken(HashSet<string> set, string token)
    {
        var text = token.Trim().ToUpperInvariant();
        if (text is "正确" or "对" or "TRUE" or "T" or "是")
        {
            set.Add("A");
            return;
        }

        if (text is "错误" or "错" or "FALSE" or "否")
        {
            set.Add("B");
            return;
        }

        if (text.Length > 1 && text.All(letter => letter is >= 'A' and <= 'F'))
        {
            foreach (var letter in text)
            {
                set.Add(letter.ToString());
            }

            return;
        }

        if (text.Length == 1 && text[0] is >= 'A' and <= 'F')
        {
            set.Add(text);
        }
    }

    private static DateTime? Latest(params DateTime?[] values)
    {
        DateTime? best = null;
        foreach (var value in values)
        {
            if (value is null)
            {
                continue;
            }

            if (best is null || value > best)
            {
                best = value;
            }
        }

        return best;
    }
}
