namespace WebSystem.Services;

/// <summary>
/// 答题模块视图模型与数据传输记录定义
/// </summary>
public sealed record QuizHomeModule(string Code, string Name, string ShortName, int? Best);

public sealed record QuizHome(
    IReadOnlyList<QuizHomeModule> Modules,
    int Rank,
    int TotalScore,
    int Gap,
    int WrongTotal,
    int WrongVision,
    int WrongProgramming,
    int WrongHardware,
    int Pending,
    int Approved,
    int Rejected);

public sealed record QuizModuleCard(
    string Code,
    string Name,
    int SortOrder,
    string DrawMode,
    int SampleCount,
    int DurationMinutes,
    bool IsOpen,
    int PublishedCount,
    int? BestScore,
    int? LastAttemptId,
    int? OpenAttemptId);

public sealed record QuizSessionChoice(string Key, string Body);

public sealed record QuizSessionItem(
    int ItemId,
    string ModuleCode,
    string ModuleName,
    string QuestionType,
    string Stem,
    int Score,
    string? ImagePath,
    IReadOnlyList<QuizSessionChoice> Choices,
    IReadOnlyList<string> Selected);

public sealed record QuizSessionNavItem(int Index, int Number, bool Answered);

public sealed record QuizSession(
    int AttemptId,
    bool IsPractice,
    string? ModuleCode,
    string? ModuleName,
    int Index,
    int Total,
    int Answered,
    DateTime? DeadlineAt,
    QuizSessionItem Item,
    IReadOnlyList<QuizSessionNavItem> NavItems);

public sealed record QuizOpen(QuizSession? Session, bool Submitted);

public sealed record QuizResultChoice(string Key, string Body, bool Correct, bool Selected);

public sealed record QuizResultItem(
    int Order,
    string ModuleName,
    string QuestionType,
    string Stem,
    int Score,
    int Awarded,
    bool Correct,
    string Explanation,
    string? ImagePath,
    IReadOnlyList<QuizResultChoice> Choices);

public sealed record QuizResultView(
    int AttemptId,
    bool IsPractice,
    string? ModuleCode,
    string? ModuleName,
    DateTime StartedAt,
    DateTime SubmittedAt,
    int Score,
    int MaxScore,
    int CorrectCount,
    int QuestionCount,
    int? ModuleBest,
    IReadOnlyList<QuizResultItem> Items);

public sealed record QuizRankView(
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
    DateTime? AchievedAt,
    bool IsMe);

public sealed record QuizBoard(
    string Board,
    IReadOnlyList<QuizRankView> Rows,
    QuizRankView Me,
    int VisionTop,
    int ProgrammingTop,
    int HardwareTop);

public sealed record QuizWrongCard(
    int QuestionId,
    string ModuleCode,
    string ModuleName,
    string QuestionType,
    string Stem,
    int Score,
    string Explanation,
    string? ImagePath,
    string MyAnswer,
    string CorrectAnswer,
    DateTime UpdatedAt);

public sealed record QuizWrongPage(
    string? ModuleCode,
    int Total,
    int Vision,
    int Programming,
    int Hardware,
    DateTime? LatestAt,
    string? LatestModuleName,
    IReadOnlyList<QuizWrongCard> Items);

public sealed record QuizPreviewRowView(
    int RowNumber,
    string Code,
    string ModuleName,
    string TypeName,
    string Stem,
    int Score,
    string ImageLabel,
    bool CanWrite,
    string Result);

public sealed record QuizSubmissionView(
    int Id,
    DateTime UpdatedAt,
    string ModuleCode,
    string ModuleName,
    string QuestionType,
    string Stem,
    int Score,
    string Explanation,
    string? ImagePath,
    string? QuestionCode,
    string Status,
    string? RejectReason,
    bool? IsPublished,
    IReadOnlyList<QuizChoice> Options,
    int OwnerId);

public sealed record QuizReviewView(
    int Id,
    string DisplayName,
    string UserName,
    DateTime CreatedAt,
    string ModuleCode,
    string ModuleName,
    string QuestionType,
    string Stem,
    string? ImagePath,
    string? QuestionCode);

public sealed record QuizBankQuestion(
    int Id,
    string? QuestionCode,
    string ModuleName,
    string QuestionType,
    string Stem,
    int Score,
    string? ImagePath,
    bool IsPublished);

public sealed record QuizBankPage(
    IReadOnlyList<QuizBankQuestion> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    string? QuestionType,
    string? ModuleCode);

public sealed record QuizPaperModule(
    string Code,
    string Name,
    string DrawMode,
    int SampleCount,
    int DurationMinutes,
    bool IsOpen,
    int PublishedCount);

public sealed record QuizPaperInput(string Code, string DrawMode, int SampleCount, int DurationMinutes, bool IsOpen);

public sealed record QuizUploadState(
    bool IsAdmin,
    string? FileName,
    IReadOnlyList<QuizPreviewRowView> Preview,
    IReadOnlyList<QuizSubmissionView> Mine,
    IReadOnlyList<QuizReviewView> Pending,
    QuizBankPage Bank,
    IReadOnlyList<QuizPaperModule> Papers);
