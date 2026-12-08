using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace WebSystem.Services;

// 题库管理扩展部分：处理批量 Excel 导入预览、管理员审核、上下架及组卷规则配置
public sealed partial class QuizService
{
    private static readonly SemaphoreSlim PreviewGate = new(1, 1);
    public const int BankPageSize = 15;
    public const int PreviewPageSize = 15;

    public byte[] BuildTemplate() => QuizExcel.BuildTemplate();

    public async Task<QuizUploadState> GetUploadAsync(CurrentUser user, string? questionType = null, string? moduleCode = null, int page = 1)
    {
        var safeType = questionType is "single" or "multiple" or "judge" ? questionType : null;
        var safeModule = QuizRules.IsModule(moduleCode) ? moduleCode : null;
        await using var connection = db.OpenConnection();
        var preview = ReadPreview(user.Id);
        var mine = await ReadMineAsync(connection, user.Id);
        var pending = user.IsAdmin ? await ReadPendingAsync(connection) : [];
        var bank = user.IsAdmin
            ? await ReadBankPageAsync(connection, safeType, safeModule, page)
            : new QuizBankPage([], 0, 1, BankPageSize, 1, null, null);
        var papers = user.IsAdmin ? await ReadPapersAsync(connection) : [];
        return new QuizUploadState(user.IsAdmin, preview?.FileName, preview?.Rows.Select(ToRowView).ToList() ?? [], mine, pending, bank, papers);
    }

    public async Task<IReadOnlyList<QuizPaperModule>> GetPapersAsync()
    {
        await using var connection = db.OpenConnection();
        return await ReadPapersAsync(connection);
    }

    public async Task<IReadOnlyList<QuizReviewView>> GetPendingReviewsAsync()
    {
        await using var connection = db.OpenConnection();
        return await ReadPendingAsync(connection);
    }

    public async Task PreviewAsync(CurrentUser user, QuizUploadFile excel, IReadOnlyList<QuizUploadFile> images)
    {
        if (!excel.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            throw new QuizException("请上传 xlsx 模板。");
        }

        await using var excelBuffer = new MemoryStream();
        await excel.Content.CopyToAsync(excelBuffer);
        if (excelBuffer.Length == 0 || excelBuffer.Length > 8_000_000)
        {
            throw new QuizException("Excel 为空或超过 8 MB。");
        }

        excelBuffer.Position = 0;
        var sheetRows = QuizExcel.Read(excelBuffer);
        if (sheetRows.Count == 0)
        {
            throw new QuizException("没有可导入的题目。");
        }

        if (sheetRows.Count > 500)
        {
            throw new QuizException("一次最多导入 500 题。");
        }

        var folder = PreviewFolder(user.Id);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        Directory.CreateDirectory(folder);
        var savedImages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var image in images)
        {
            var original = Path.GetFileName(image.FileName);
            var extension = Path.GetExtension(original);
            if (!ImageExtensions.Contains(extension))
            {
                continue;
            }

            await using var buffer = new MemoryStream();
            await image.Content.CopyToAsync(buffer);
            if (buffer.Length == 0 || buffer.Length > 5_000_000)
            {
                throw new QuizException($"配图 {original} 为空或超过 5 MB。");
            }

            var stored = Guid.NewGuid().ToString("N") + extension.ToLowerInvariant();
            await File.WriteAllBytesAsync(Path.Combine(folder, stored), buffer.ToArray());
            savedImages[original] = stored;
        }

        await using var connection = db.OpenConnection();
        var existing = await ReadQuestionCodesAsync(connection);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<QuizPreviewStoredRow>();
        foreach (var sheetRow in sheetRows)
        {
            var stored = new QuizPreviewStoredRow { RowNumber = sheetRow.RowNumber };
            if (!QuizExcel.TryParse(sheetRow.Cells, out var draft, out var error) || draft is null)
            {
                stored.Stem = sheetRow.Cells.TryGetValue("题干", out var stem) ? stem : "";
                stored.Result = error ?? "无法识别这一行";
                rows.Add(stored);
                continue;
            }

            stored.Draft = draft;
            stored.Code = draft.QuestionCode ?? "";
            stored.ModuleName = QuizRules.ModuleName(draft.ModuleCode);
            stored.TypeName = QuizRules.TypeName(draft.QuestionType);
            stored.Stem = draft.Stem;
            stored.Score = draft.Score;
            stored.ImageLabel = draft.ImageFileName is null ? "无" : "有";
            if (draft.QuestionCode is not null && !seen.Add(draft.QuestionCode))
            {
                stored.Result = "题目编号在本次文件中重复";
                rows.Add(stored);
                continue;
            }

            if (draft.ImageFileName is not null)
            {
                if (!savedImages.TryGetValue(draft.ImageFileName, out var storedName))
                {
                    stored.Result = "找不到配图";
                    rows.Add(stored);
                    continue;
                }

                stored.ImageStoredName = storedName;
            }

            var plan = QuizRules.PlanImport(user.IsAdmin, draft.QuestionCode, draft.QuestionCode is not null && existing.Contains(draft.QuestionCode));
            if (plan.Action == "reject")
            {
                stored.Result = plan.Error ?? "不能修改已上架或他人的题目";
                rows.Add(stored);
                continue;
            }

            stored.CanWrite = true;
            stored.Result = user.IsAdmin
                ? plan.Action == "update" ? "更新已有题目" : "新增"
                : "可提交 · 新增";
            rows.Add(stored);
        }

        var document = new QuizPreviewDocument { FileName = Path.GetFileName(excel.FileName), Rows = rows };
        await File.WriteAllTextAsync(PreviewPath(user.Id), JsonSerializer.Serialize(document, JsonOptions));
    }

    public async Task<string> CommitPreviewAsync(CurrentUser user)
    {
        await PreviewGate.WaitAsync();
        try
        {
            var preview = ReadPreview(user.Id) ?? throw new QuizException("请先上传并预览。");
            var writable = preview.Rows.Where(row => row.CanWrite && row.Draft is not null).ToList();
            if (writable.Count == 0)
            {
                throw new QuizException("没有可以写入的题目。");
            }

            await using var connection = db.OpenConnection();
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            var existing = await ReadQuestionCodesAsync(connection, transaction);
            var written = 0;
            var skipped = 0;
            foreach (var row in writable)
            {
                var draft = row.Draft!;
                var codeTaken = draft.QuestionCode is not null && existing.Contains(draft.QuestionCode);
                var plan = QuizRules.PlanImport(user.IsAdmin, draft.QuestionCode, codeTaken);
                if (plan.Action == "reject")
                {
                    skipped++;
                    continue;
                }

                var imagePath = row.ImageStoredName is null ? null : PublishPreviewImage(user.Id, row.ImageStoredName);
                if (user.IsAdmin)
                {
                    await UpsertQuestionAsync(connection, transaction, user.Id, draft, imagePath, plan.Action == "update");
                    if (draft.QuestionCode is not null)
                    {
                        existing.Add(draft.QuestionCode);
                    }
                }
                else
                {
                    await InsertSubmissionAsync(connection, transaction, user.Id, draft, imagePath);
                }

                written++;
            }

            if (written == 0)
            {
                await transaction.RollbackAsync();
                throw new QuizException("这些题目现在都不能写入，请重新预览。");
            }

            await transaction.CommitAsync();
            DeletePreview(user.Id);
            var verb = user.IsAdmin ? "写入" : "提交审核";
            return skipped == 0 ? $"已{verb} {written} 题。" : $"已{verb} {written} 题，另有 {skipped} 题因编号已存在未写入。";
        }
        finally
        {
            PreviewGate.Release();
        }
    }

    public async Task ApproveAsync(CurrentUser user, int submissionId)
    {
        if (!user.IsAdmin)
        {
            throw new QuizException("只有管理员可以审核。");
        }

        await using var connection = db.OpenConnection();
        var submission = await ReadSubmissionAsync(connection, submissionId, null) ?? throw new QuizException("找不到这条提交。");
        if (submission.Status != "pending")
        {
            throw new QuizException("这条提交已经处理过。");
        }

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        var existing = await ReadQuestionCodesAsync(connection, transaction);
        if (submission.QuestionCode is not null && existing.Contains(submission.QuestionCode))
        {
            throw new QuizException("题目编号已被使用，请驳回并让提交人修改。");
        }

        var draft = DraftFromSubmission(submission);
        var questionId = await UpsertQuestionAsync(connection, transaction, submission.OwnerId, draft, submission.ImagePath, false);
        await using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = """
UPDATE QuizSubmissions
SET Status = N'approved', RejectReason = NULL, QuestionId = @QuestionId, UpdatedAt = SYSUTCDATETIME()
WHERE Id = @Id AND Status = N'pending'
""";
        update.Parameters.AddWithValue("@QuestionId", questionId);
        update.Parameters.AddWithValue("@Id", submissionId);
        await update.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    public async Task RejectAsync(CurrentUser user, int submissionId, string? reason)
    {
        if (!user.IsAdmin)
        {
            throw new QuizException("只有管理员可以审核。");
        }

        var text = (reason ?? "").Trim();
        if (text.Length == 0)
        {
            throw new QuizException("驳回必须填写原因。");
        }

        if (text.Length > 500)
        {
            throw new QuizException("驳回原因不超过 500 字。");
        }

        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
UPDATE QuizSubmissions
SET Status = N'rejected', RejectReason = @Reason, UpdatedAt = SYSUTCDATETIME()
WHERE Id = @Id AND Status = N'pending'
""";
        command.Parameters.AddWithValue("@Reason", text);
        command.Parameters.AddWithValue("@Id", submissionId);
        if (await command.ExecuteNonQueryAsync() == 0)
        {
            throw new QuizException("这条提交已经处理过。");
        }
    }

    public async Task ResubmitAsync(CurrentUser user, int submissionId, IReadOnlyDictionary<string, string> cells, QuizUploadFile? image, bool clearImage)
    {
        if (!QuizExcel.TryParse(cells, out var draft, out var error) || draft is null)
        {
            throw new QuizException(error ?? "题目不完整。");
        }

        await using var connection = db.OpenConnection();
        var submission = await ReadSubmissionAsync(connection, submissionId, user.Id) ?? throw new QuizException("找不到这条提交。");
        if (submission.Status is not ("pending" or "rejected"))
        {
            throw new QuizException("已通过的题目不能再修改。");
        }

        var existing = await ReadQuestionCodesAsync(connection);
        var plan = QuizRules.PlanImport(false, draft.QuestionCode, draft.QuestionCode is not null && existing.Contains(draft.QuestionCode));
        if (plan.Action == "reject")
        {
            throw new QuizException(plan.Error ?? "不能修改已上架或他人的题目");
        }

        string? imagePath = clearImage || draft.ClearImage ? null : submission.ImagePath;
        if (image is not null && image.Content is not null)
        {
            imagePath = await SaveUploadAsync(image);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """
UPDATE QuizSubmissions
SET ModuleCode = @Module, QuestionCode = @Code, QuestionType = @Type, Stem = @Stem, Score = @Score,
    Explanation = @Explanation, ImagePath = @Image, OptionsJson = @Options, Status = N'pending',
    RejectReason = NULL, UpdatedAt = SYSUTCDATETIME()
WHERE Id = @Id AND UserId = @UserId AND Status IN (N'pending', N'rejected')
""";
        BindDraft(command, draft, imagePath);
        command.Parameters.AddWithValue("@Id", submissionId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        if (await command.ExecuteNonQueryAsync() == 0)
        {
            throw new QuizException("这条提交不能再修改。");
        }
    }

    public async Task SetPublishedAsync(CurrentUser user, int questionId, bool published)
    {
        if (!user.IsAdmin)
        {
            throw new QuizException("只有管理员可以上下架。");
        }

        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE QuizQuestions SET IsPublished = @Published, UpdatedAt = SYSUTCDATETIME() WHERE Id = @Id";
        command.Parameters.AddWithValue("@Published", published);
        command.Parameters.AddWithValue("@Id", questionId);
        if (await command.ExecuteNonQueryAsync() == 0)
        {
            throw new QuizException("找不到这道题。");
        }
    }

    public async Task SavePaperAsync(CurrentUser user, IReadOnlyList<QuizPaperInput> modules)
    {
        if (!user.IsAdmin)
        {
            throw new QuizException("只有管理员可以设置组卷。");
        }

        var byCode = modules.ToDictionary(item => item.Code, StringComparer.Ordinal);
        if (QuizRules.ExamModules.Any(module => !byCode.ContainsKey(module.Code)))
        {
            throw new QuizException("所有答题模块都要设置。");
        }

        foreach (var module in modules)
        {
            if (!QuizRules.IsExamModule(module.Code))
            {
                throw new QuizException("不能新增模块。");
            }

            if (module.DrawMode is not ("all" or "sample"))
            {
                throw new QuizException("组卷方式不正确。");
            }

            if (module.DurationMinutes is < 1 or > 240)
            {
                throw new QuizException("答题时长须在 1 到 240 分钟之间。");
            }

            if (module.DrawMode == "sample" && module.SampleCount is < 1 or > 500)
            {
                throw new QuizException("抽题数量须在 1 到 500 之间。");
            }
        }

        await using var connection = db.OpenConnection();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        foreach (var module in modules)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
UPDATE QuizModules
SET DrawMode = @Mode, SampleCount = @Count, DurationMinutes = @Minutes, IsOpen = @Open
WHERE Code = @Code
""";
            command.Parameters.AddWithValue("@Mode", module.DrawMode);
            command.Parameters.AddWithValue("@Count", Math.Max(module.SampleCount, 1));
            command.Parameters.AddWithValue("@Minutes", module.DurationMinutes);
            command.Parameters.AddWithValue("@Open", module.IsOpen);
            command.Parameters.AddWithValue("@Code", module.Code);
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    private async Task<int> UpsertQuestionAsync(SqlConnection connection, SqlTransaction transaction, int createdBy, QuizDraft draft, string? imagePath, bool update)
    {
        int questionId;
        string? keptImage = null;
        if (update && draft.QuestionCode is not null)
        {
            await using var find = connection.CreateCommand();
            find.Transaction = transaction;
            find.CommandText = "SELECT Id, ImagePath FROM QuizQuestions WHERE QuestionCode = @Code";
            find.Parameters.AddWithValue("@Code", draft.QuestionCode);
            await using var reader = await find.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                questionId = reader.GetInt32(0);
                keptImage = reader.IsDBNull(1) ? null : reader.GetString(1);
            }
            else
            {
                update = false;
                questionId = 0;
            }
        }
        else
        {
            questionId = 0;
        }

        var finalImage = imagePath ?? (draft.ClearImage ? null : keptImage);
        if (update)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
UPDATE QuizQuestions
SET ModuleCode = @Module, Stem = @Stem, QuestionType = @Type, Score = @Score, Explanation = @Explanation,
    ImagePath = @Image, UpdatedAt = SYSUTCDATETIME()
WHERE Id = @Id
""";
            BindQuestion(command, draft, finalImage);
            command.Parameters.AddWithValue("@Id", questionId);
            await command.ExecuteNonQueryAsync();
            await using var remove = connection.CreateCommand();
            remove.Transaction = transaction;
            remove.CommandText = "DELETE FROM QuizOptions WHERE QuestionId = @Id";
            remove.Parameters.AddWithValue("@Id", questionId);
            await remove.ExecuteNonQueryAsync();
        }
        else
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
INSERT INTO QuizQuestions(ModuleCode, QuestionCode, Stem, QuestionType, Score, Explanation, ImagePath, IsPublished, CreatedBy)
OUTPUT INSERTED.Id
VALUES (@Module, @Code, @Stem, @Type, @Score, @Explanation, @Image, 1, @CreatedBy)
""";
            BindQuestion(command, draft, finalImage);
            command.Parameters.AddWithValue("@Code", (object?)draft.QuestionCode ?? DBNull.Value);
            command.Parameters.AddWithValue("@CreatedBy", createdBy);
            questionId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        await InsertOptionsAsync(connection, transaction, questionId, draft.Options);
        return questionId;
    }

    private static async Task InsertSubmissionAsync(SqlConnection connection, SqlTransaction transaction, int userId, QuizDraft draft, string? imagePath)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
INSERT INTO QuizSubmissions(
    UserId, ModuleCode, QuestionCode, QuestionType, Stem, Score, Explanation, ImagePath, OptionsJson, Status)
VALUES (@UserId, @Module, @Code, @Type, @Stem, @Score, @Explanation, @Image, @Options, N'pending')
""";
        command.Parameters.AddWithValue("@UserId", userId);
        BindDraft(command, draft, imagePath);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task InsertOptionsAsync(SqlConnection connection, SqlTransaction transaction, int questionId, IReadOnlyList<QuizOptionDraft> options)
    {
        var order = 0;
        foreach (var option in options)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
INSERT INTO QuizOptions(QuestionId, OptionKey, Body, IsCorrect, SortOrder)
VALUES (@QuestionId, @Key, @Body, @Correct, @Sort)
""";
            command.Parameters.AddWithValue("@QuestionId", questionId);
            command.Parameters.AddWithValue("@Key", option.Key);
            command.Parameters.AddWithValue("@Body", option.Body);
            command.Parameters.AddWithValue("@Correct", option.IsCorrect);
            command.Parameters.AddWithValue("@Sort", order++);
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task<List<QuizSubmissionView>> ReadMineAsync(SqlConnection connection, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT s.Id, s.UpdatedAt, s.ModuleCode, s.QuestionType, s.Stem, s.Score, s.Explanation, s.ImagePath, s.QuestionCode,
       s.Status, s.RejectReason, s.OptionsJson, q.IsPublished, s.UserId
FROM QuizSubmissions s
LEFT JOIN QuizQuestions q ON q.Id = s.QuestionId
WHERE s.UserId = @UserId
ORDER BY s.UpdatedAt DESC, s.Id DESC
""";
        command.Parameters.AddWithValue("@UserId", userId);
        var list = new List<QuizSubmissionView>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(ReadSubmissionRow(reader, userId));
        }

        return list;
    }

    private async Task<QuizSubmissionView?> ReadSubmissionAsync(SqlConnection connection, int submissionId, int? userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT s.Id, s.UpdatedAt, s.ModuleCode, s.QuestionType, s.Stem, s.Score, s.Explanation, s.ImagePath, s.QuestionCode,
       s.Status, s.RejectReason, s.OptionsJson, q.IsPublished, s.UserId
FROM QuizSubmissions s
LEFT JOIN QuizQuestions q ON q.Id = s.QuestionId
WHERE s.Id = @Id AND (@UserId IS NULL OR s.UserId = @UserId)
""";
        command.Parameters.AddWithValue("@Id", submissionId);
        AddOptionalInt(command, "@UserId", userId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return ReadSubmissionRow(reader, reader.GetInt32(13));
    }

    private static QuizSubmissionView ReadSubmissionRow(SqlDataReader reader, int userId)
    {
        _ = userId;
        return new QuizSubmissionView(
            reader.GetInt32(0),
            ReadTime(reader, 1),
            reader.GetString(2),
            QuizRules.ModuleName(reader.GetString(2)),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt32(5),
            reader.GetString(6),
            SafeImage(reader.IsDBNull(7) ? null : reader.GetString(7)),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.IsDBNull(12) ? null : reader.GetBoolean(12),
            ReadChoices(reader.GetString(11)),
            reader.GetInt32(13));
    }

    private static async Task<List<QuizReviewView>> ReadPendingAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT s.Id, u.DisplayName, u.UserName, s.CreatedAt, s.ModuleCode, s.QuestionType, s.Stem, s.ImagePath, s.QuestionCode
FROM QuizSubmissions s
JOIN Users u ON u.Id = s.UserId
WHERE s.Status = N'pending'
ORDER BY s.CreatedAt, s.Id
""";
        var list = new List<QuizReviewView>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new QuizReviewView(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                ReadTime(reader, 3),
                reader.GetString(4),
                QuizRules.ModuleName(reader.GetString(4)),
                QuizRules.TypeName(reader.GetString(5)),
                reader.GetString(6),
                SafeImage(reader.IsDBNull(7) ? null : reader.GetString(7)),
                reader.IsDBNull(8) ? null : reader.GetString(8)));
        }

        return list;
    }

    private static async Task<QuizBankPage> ReadBankPageAsync(SqlConnection connection, string? questionType, string? moduleCode, int page)
    {
        int totalCount;
        await using (var countCmd = connection.CreateCommand())
        {
            countCmd.CommandText = """
SELECT COUNT(1)
FROM QuizQuestions
WHERE (@Type IS NULL OR QuestionType = @Type)
  AND (@Module IS NULL OR ModuleCode = @Module)
""";
            countCmd.Parameters.AddWithValue("@Type", (object?)questionType ?? DBNull.Value);
            countCmd.Parameters.AddWithValue("@Module", (object?)moduleCode ?? DBNull.Value);
            totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync());
        }

        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)BankPageSize));
        var safePage = Math.Clamp(page, 1, totalPages);
        var offset = (safePage - 1) * BankPageSize;

        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, QuestionCode, ModuleCode, QuestionType, Stem, Score, ImagePath, IsPublished
FROM QuizQuestions
WHERE (@Type IS NULL OR QuestionType = @Type)
  AND (@Module IS NULL OR ModuleCode = @Module)
ORDER BY UpdatedAt DESC, Id DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
""";
        command.Parameters.AddWithValue("@Type", (object?)questionType ?? DBNull.Value);
        command.Parameters.AddWithValue("@Module", (object?)moduleCode ?? DBNull.Value);
        command.Parameters.AddWithValue("@Offset", offset);
        command.Parameters.AddWithValue("@PageSize", BankPageSize);
        var list = new List<QuizBankQuestion>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new QuizBankQuestion(
                reader.GetInt32(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                QuizRules.ModuleName(reader.GetString(2)),
                QuizRules.TypeName(reader.GetString(3)),
                reader.GetString(4),
                reader.GetInt32(5),
                SafeImage(reader.IsDBNull(6) ? null : reader.GetString(6)),
                reader.GetBoolean(7)));
        }

        return new QuizBankPage(list, totalCount, safePage, BankPageSize, totalPages, questionType, moduleCode);
    }

    private static async Task<List<QuizPaperModule>> ReadPapersAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT m.Code, m.Name, m.DrawMode, m.SampleCount, m.DurationMinutes, m.IsOpen,
       CASE WHEN m.Code = N'mixed'
            THEN (SELECT COUNT(1) FROM QuizQuestions q WHERE q.IsPublished = 1 AND q.ModuleCode IN (N'vision', N'programming', N'hardware'))
            ELSE (SELECT COUNT(1) FROM QuizQuestions q WHERE q.ModuleCode = m.Code AND q.IsPublished = 1)
       END
FROM QuizModules m
ORDER BY m.SortOrder, m.Code
""";
        var list = new List<QuizPaperModule>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new QuizPaperModule(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetBoolean(5),
                reader.GetInt32(6)));
        }

        return list;
    }

    private static async Task<HashSet<string>> ReadQuestionCodesAsync(SqlConnection connection, SqlTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT QuestionCode FROM QuizQuestions WHERE QuestionCode IS NOT NULL AND QuestionCode <> N''";
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            codes.Add(reader.GetString(0));
        }

        return codes;
    }

    private static void BindDraft(SqlCommand command, QuizDraft draft, string? imagePath)
    {
        command.Parameters.AddWithValue("@Module", draft.ModuleCode);
        command.Parameters.AddWithValue("@Code", (object?)draft.QuestionCode ?? DBNull.Value);
        command.Parameters.AddWithValue("@Type", draft.QuestionType);
        command.Parameters.AddWithValue("@Stem", draft.Stem);
        command.Parameters.AddWithValue("@Score", draft.Score);
        command.Parameters.AddWithValue("@Explanation", draft.Explanation);
        command.Parameters.AddWithValue("@Image", (object?)imagePath ?? DBNull.Value);
        command.Parameters.AddWithValue("@Options", JsonSerializer.Serialize(draft.Options.Select(option => new QuizChoice(option.Key, option.Body, option.IsCorrect)), JsonOptions));
    }

    private static void BindQuestion(SqlCommand command, QuizDraft draft, string? imagePath)
    {
        command.Parameters.AddWithValue("@Module", draft.ModuleCode);
        command.Parameters.AddWithValue("@Stem", draft.Stem);
        command.Parameters.AddWithValue("@Type", draft.QuestionType);
        command.Parameters.AddWithValue("@Score", draft.Score);
        command.Parameters.AddWithValue("@Explanation", draft.Explanation);
        command.Parameters.AddWithValue("@Image", (object?)imagePath ?? DBNull.Value);
    }

    private static QuizDraft DraftFromSubmission(QuizSubmissionView submission) => new(
        submission.QuestionCode,
        submission.ModuleCode,
        submission.QuestionType,
        submission.Stem,
        submission.Score,
        submission.Explanation,
        null,
        false,
        submission.Options.Select(option => new QuizOptionDraft(option.Key, option.Body, option.Correct)).ToList());

    private async Task<string> SaveUploadAsync(QuizUploadFile image)
    {
        var extension = Path.GetExtension(Path.GetFileName(image.FileName));
        if (!ImageExtensions.Contains(extension))
        {
            throw new QuizException("配图只支持 jpg、png、gif、webp、bmp。");
        }

        await using var buffer = new MemoryStream();
        await image.Content.CopyToAsync(buffer);
        if (buffer.Length == 0 || buffer.Length > 5_000_000)
        {
            throw new QuizException("配图为空或超过 5 MB。");
        }

        var folder = Path.Combine(environment.WebRootPath, "uploads", "quiz");
        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + extension.ToLowerInvariant();
        await File.WriteAllBytesAsync(Path.Combine(folder, name), buffer.ToArray());
        return "/uploads/quiz/" + name;
    }

    private string PublishPreviewImage(int userId, string storedName)
    {
        var source = Path.GetFullPath(Path.Combine(PreviewFolder(userId), Path.GetFileName(storedName)));
        var root = Path.GetFullPath(PreviewFolder(userId) + Path.DirectorySeparatorChar);
        if (!source.StartsWith(root, StringComparison.Ordinal) || !File.Exists(source))
        {
            throw new QuizException("找不到配图。");
        }

        var folder = Path.Combine(environment.WebRootPath, "uploads", "quiz");
        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + Path.GetExtension(source).ToLowerInvariant();
        File.Copy(source, Path.Combine(folder, name));
        return "/uploads/quiz/" + name;
    }

    private QuizPreviewDocument? ReadPreview(int userId)
    {
        var path = PreviewPath(userId);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<QuizPreviewDocument>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void DeletePreview(int userId)
    {
        var folder = PreviewFolder(userId);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    private string PreviewFolder(int userId) => Path.Combine(environment.ContentRootPath, "App_Data", "quiz-previews", userId.ToString());

    private string PreviewPath(int userId) => Path.Combine(PreviewFolder(userId), "preview.json");

    private static QuizPreviewRowView ToRowView(QuizPreviewStoredRow row) => new(
        row.RowNumber,
        string.IsNullOrWhiteSpace(row.Code) ? "—" : row.Code,
        row.ModuleName,
        row.TypeName,
        row.Stem,
        row.Score,
        row.ImageLabel,
        row.CanWrite,
        row.Result);

    private sealed class QuizPreviewDocument
    {
        public string FileName { get; set; } = "";
        public List<QuizPreviewStoredRow> Rows { get; set; } = [];
    }

    private sealed class QuizPreviewStoredRow
    {
        public int RowNumber { get; set; }
        public string Code { get; set; } = "";
        public string ModuleName { get; set; } = "";
        public string TypeName { get; set; } = "";
        public string Stem { get; set; } = "";
        public int Score { get; set; }
        public string ImageLabel { get; set; } = "无";
        public bool CanWrite { get; set; }
        public string Result { get; set; } = "";
        public string? ImageStoredName { get; set; }
        public QuizDraft? Draft { get; set; }
    }
}

public sealed record QuizUploadFile(string FileName, Stream Content);
