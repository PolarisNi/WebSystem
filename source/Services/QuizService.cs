using System.Text.Json;
using Microsoft.Data.SqlClient;
using WebSystem.Data;

namespace WebSystem.Services;

/// <summary>
/// 答题核心业务服务（考试开卷、答题保存、交卷判分、错题本与排行榜）
/// </summary>
public sealed partial class QuizService(AppDb db, IWebHostEnvironment environment)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp"
    };

    public async Task<QuizHome> GetHomeAsync(CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        var modules = await ReadModulesAsync(connection, user.Id);
        var ranks = await ReadRanksAsync(connection, QuizRules.Total);
        var mine = ranks.FirstOrDefault(row => row.UserId == user.Id) ?? ranks.LastOrDefault();
        var wrongs = await ReadWrongCountsAsync(connection, user.Id);
        var submissions = await ReadSubmissionCountsAsync(connection, user.Id);
        return new QuizHome(
            modules.Select(card => new QuizHomeModule(card.Code, card.Name, QuizRules.ShortName(card.Code), card.BestScore)).ToList(),
            mine?.Rank ?? 1,
            mine?.Score ?? 0,
            mine?.Gap ?? 0,
            wrongs.Values.Sum(),
            wrongs.GetValueOrDefault(QuizRules.Vision),
            wrongs.GetValueOrDefault(QuizRules.Programming),
            wrongs.GetValueOrDefault(QuizRules.Hardware),
            submissions.GetValueOrDefault("pending"),
            submissions.GetValueOrDefault("approved"),
            submissions.GetValueOrDefault("rejected"));
    }

    public async Task<IReadOnlyList<QuizModuleCard>> GetModulesAsync(CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        return await ReadModulesAsync(connection, user.Id);
    }

    public async Task<int> StartFormalAsync(CurrentUser user, string moduleCode)
    {
        if (!QuizRules.IsExamModule(moduleCode))
        {
            throw new QuizException("模块不存在。");
        }

        await using var connection = db.OpenConnection();
        var module = (await ReadModulesAsync(connection, user.Id)).FirstOrDefault(item => item.Code == moduleCode)
            ?? throw new QuizException("模块不存在。");
        if (!module.IsOpen)
        {
            throw new QuizException("该模块未开放。");
        }

        if (module.OpenAttemptId is int openId)
        {
            var deadline = await ReadDeadlineAsync(connection, openId, user.Id);
            if (deadline is null || deadline > DateTime.UtcNow)
            {
                return openId;
            }

            await GradeAsync(connection, null, user, openId, null, null);
        }

        var isMixed = QuizRules.IsMixed(moduleCode);
        var questions = isMixed
            ? await ReadAllPublishedAsync(connection)
            : await ReadPublishedAsync(connection, moduleCode);
        if (questions.Count == 0)
        {
            throw new QuizException(isMixed ? "题库里还没有已上架题目。" : "该模块还没有已上架题目。");
        }

        var drawCount = string.Equals(module.DrawMode, "sample", StringComparison.OrdinalIgnoreCase) && module.SampleCount > 0
            ? Math.Min(module.SampleCount, questions.Count)
            : questions.Count;
        var paper = QuizRules.Shuffle(questions).Take(drawCount).Select(OrderOptions).ToList();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        var existing = await FindOpenAttemptAsync(connection, transaction, user.Id, moduleCode);
        if (existing is int resumed)
        {
            await transaction.CommitAsync();
            return resumed;
        }

        var attemptId = await InsertAttemptAsync(connection, transaction, user.Id, moduleCode, false, module.DurationMinutes, paper);
        await transaction.CommitAsync();
        return attemptId;
    }

    public async Task<int> StartPracticeAsync(CurrentUser user, int? questionId, string? moduleCode)
    {
        if (moduleCode is not null && !QuizRules.IsModule(moduleCode))
        {
            throw new QuizException("模块不存在。");
        }

        await using var connection = db.OpenConnection();
        var wrongs = await ReadWrongSnapshotsAsync(connection, user.Id, questionId, moduleCode);
        if (questionId is not null && wrongs.Count == 0)
        {
            throw new QuizException("这道题不在错题记录里。");
        }

        if (wrongs.Count == 0)
        {
            throw new QuizException("还没有可以再练的错题。");
        }

        return await InsertPracticeAsync(connection, user.Id, QuizRules.Shuffle(wrongs).Select(OrderOptions).ToList());
    }

    public async Task<int> RestartPracticeAsync(CurrentUser user, int attemptId)
    {
        await using var connection = db.OpenConnection();
        var source = await ReadAttemptHeadAsync(connection, attemptId, user.Id) ?? throw new QuizException("找不到这次再练。");
        if (!source.IsPractice)
        {
            throw new QuizException("这不是一次再练。");
        }

        var ids = await ReadAttemptQuestionIdsAsync(connection, attemptId);
        var wrongs = await ReadWrongSnapshotsAsync(connection, user.Id, null, null);
        var selected = wrongs.Where(item => ids.Contains(item.QuestionId)).ToList();
        if (selected.Count == 0)
        {
            throw new QuizException("这些题已经不在错题记录里。");
        }

        return await InsertPracticeAsync(connection, user.Id, QuizRules.Shuffle(selected).Select(OrderOptions).ToList());
    }

    public async Task<QuizOpen> OpenAsync(CurrentUser user, int attemptId, int index)
    {
        await using var connection = db.OpenConnection();
        var head = await ReadAttemptHeadAsync(connection, attemptId, user.Id);
        if (head is null)
        {
            return new QuizOpen(null, false);
        }

        if (head.SubmittedAt is not null)
        {
            return new QuizOpen(null, true);
        }

        if (!head.IsPractice && head.DeadlineAt is DateTime deadline && deadline <= DateTime.UtcNow)
        {
            await GradeAsync(connection, null, user, attemptId, null, null);
            return new QuizOpen(null, true);
        }

        var items = await ReadItemsAsync(connection, attemptId);
        if (items.Count == 0)
        {
            return new QuizOpen(null, false);
        }

        var safeIndex = Math.Clamp(index, 0, items.Count - 1);
        var item = items[safeIndex];
        var choices = ReadChoices(item.OptionsJson).Select(choice => new QuizSessionChoice(choice.Key, choice.Body)).ToList();
        var navItems = items
            .Select((row, i) => new QuizSessionNavItem(i, i + 1, !string.IsNullOrEmpty(row.SelectedKeys)))
            .ToList();
        var session = new QuizSession(
            attemptId,
            head.IsPractice,
            head.ModuleCode,
            QuizRules.ModuleName(head.ModuleCode),
            safeIndex,
            items.Count,
            navItems.Count(row => row.Answered),
            head.IsPractice ? null : head.DeadlineAt,
            new QuizSessionItem(
                item.Id,
                item.ModuleCode,
                QuizRules.ModuleName(item.ModuleCode),
                item.QuestionType,
                item.Stem,
                item.Score,
                SafeImage(item.ImagePath),
                choices,
                QuizRules.NormalizeKeys([item.SelectedKeys]).OrderBy(key => key).ToList()),
            navItems);
        return new QuizOpen(session, false);
    }

    public async Task SaveAnswerAsync(CurrentUser user, int attemptId, int itemId, IEnumerable<string>? keys)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
UPDATE QuizAttemptItems
SET SelectedKeys = @Keys
WHERE Id = @ItemId AND AttemptId = @AttemptId
  AND EXISTS (
      SELECT 1 FROM QuizAttempts
      WHERE Id = @AttemptId AND UserId = @UserId AND SubmittedAt IS NULL)
""";
        command.Parameters.AddWithValue("@Keys", QuizRules.JoinKeys(keys));
        command.Parameters.AddWithValue("@ItemId", itemId);
        command.Parameters.AddWithValue("@AttemptId", attemptId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<int?> SubmitAsync(CurrentUser user, int attemptId, int? itemId, IEnumerable<string>? keys)
    {
        await using var connection = db.OpenConnection();
        if (itemId is int current)
        {
            await SaveAnswerAsync(user, attemptId, current, keys);
        }

        var head = await ReadAttemptHeadAsync(connection, attemptId, user.Id);
        if (head is null)
        {
            return null;
        }

        if (head.SubmittedAt is not null)
        {
            return attemptId;
        }

        await GradeAsync(connection, null, user, attemptId, itemId, keys);
        return attemptId;
    }

    public async Task<QuizResultView?> GetResultAsync(CurrentUser user, int attemptId)
    {
        await using var connection = db.OpenConnection();
        var head = await ReadAttemptHeadAsync(connection, attemptId, user.Id);
        if (head?.SubmittedAt is not DateTime submitted)
        {
            return null;
        }

        var items = await ReadItemsAsync(connection, attemptId);
        int? best = null;
        if (!head.IsPractice && head.ModuleCode is not null)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = QuizRules.IsMixed(head.ModuleCode)
                ? """
SELECT MAX(Score) FROM QuizAttempts
WHERE UserId = @UserId AND ModuleCode = @Module AND IsPractice = 0 AND SubmittedAt IS NOT NULL
"""
                : """
SELECT MAX(s.ModuleScore)
FROM (
    SELECT SUM(i.Awarded) AS ModuleScore
    FROM QuizAttempts a
    JOIN QuizAttemptItems i ON i.AttemptId = a.Id
    WHERE a.UserId = @UserId AND a.IsPractice = 0 AND a.SubmittedAt IS NOT NULL AND i.ModuleCode = @Module
    GROUP BY a.Id
) s
""";
            command.Parameters.AddWithValue("@UserId", user.Id);
            command.Parameters.AddWithValue("@Module", head.ModuleCode);
            var value = await command.ExecuteScalarAsync();
            best = value is int number ? number : null;
        }

        return new QuizResultView(
            attemptId,
            head.IsPractice,
            head.ModuleCode,
            QuizRules.ModuleName(head.ModuleCode),
            head.StartedAt,
            submitted,
            head.Score,
            head.MaxScore,
            head.CorrectCount,
            head.QuestionCount,
            best,
            items.Select((item, index) =>
            {
                var choices = ReadChoices(item.OptionsJson);
                var selected = QuizRules.NormalizeKeys([item.SelectedKeys]);
                return new QuizResultItem(
                    index + 1,
                    QuizRules.ModuleName(item.ModuleCode),
                    item.QuestionType,
                    item.Stem,
                    item.Score,
                    item.Awarded,
                    item.IsCorrect,
                    string.IsNullOrWhiteSpace(item.Explanation)
                        ? item.IsCorrect ? "你的答案与标准答案一致。" : "须与标准答案完全一致才得分。"
                        : item.Explanation,
                    SafeImage(item.ImagePath),
                    choices.Select(choice => new QuizResultChoice(choice.Key, choice.Body, choice.Correct, selected.Contains(choice.Key))).ToList());
            }).ToList());
    }

    public async Task<QuizBoard> GetBoardAsync(CurrentUser user, string? board)
    {
        var selected = board is QuizRules.Vision or QuizRules.Programming or QuizRules.Hardware ? board : QuizRules.Total;
        await using var connection = db.OpenConnection();
        var ranks = await ReadRanksAsync(connection, selected);
        var rows = ranks.Select(row => ToView(row, row.UserId == user.Id)).ToList();
        var mine = rows.FirstOrDefault(row => row.IsMe) ?? rows.LastOrDefault()
            ?? new QuizRankView(1, user.Id, user.UserName, user.DisplayName, user.AvatarHue, 0, 0, 0, 0, 0, null, true);
        if (!rows.Any(row => row.IsMe))
        {
            rows.Add(mine);
        }

        return new QuizBoard(
            selected,
            rows,
            mine,
            rows.Count == 0 ? 0 : rows.Max(row => row.Vision),
            rows.Count == 0 ? 0 : rows.Max(row => row.Programming),
            rows.Count == 0 ? 0 : rows.Max(row => row.Hardware));
    }

    public async Task<QuizWrongPage> GetWrongsAsync(CurrentUser user, string? moduleCode)
    {
        if (moduleCode is not null && !QuizRules.IsModule(moduleCode))
        {
            moduleCode = null;
        }

        await using var connection = db.OpenConnection();
        var counts = await ReadWrongCountsAsync(connection, user.Id);
        var items = await ReadWrongSnapshotsAsync(connection, user.Id, null, moduleCode);
        var latest = items.OrderByDescending(item => item.UpdatedAt).FirstOrDefault();
        return new QuizWrongPage(
            moduleCode,
            counts.Values.Sum(),
            counts.GetValueOrDefault(QuizRules.Vision),
            counts.GetValueOrDefault(QuizRules.Programming),
            counts.GetValueOrDefault(QuizRules.Hardware),
            latest?.UpdatedAt,
            latest is null ? null : QuizRules.ModuleName(latest.ModuleCode),
            items.Select(item =>
            {
                var choices = ReadChoices(item.OptionsJson);
                return new QuizWrongCard(
                    item.QuestionId,
                    item.ModuleCode,
                    QuizRules.ModuleName(item.ModuleCode),
                    item.QuestionType,
                    item.Stem,
                    item.Score,
                    item.Explanation,
                    SafeImage(item.ImagePath),
                    QuizRules.DescribeAnswer(item.QuestionType, choices, [item.SelectedKeys]),
                    QuizRules.DescribeAnswer(item.QuestionType, choices, choices.Where(choice => choice.Correct).Select(choice => choice.Key)),
                    item.UpdatedAt);
            }).ToList());
    }

    private async Task<int> InsertPracticeAsync(SqlConnection connection, int userId, IReadOnlyList<QuestionSnapshot> paper)
    {
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var clearItems = connection.CreateCommand())
        {
            clearItems.Transaction = transaction;
            clearItems.CommandText = """
DELETE i FROM QuizAttemptItems i
JOIN QuizAttempts a ON a.Id = i.AttemptId
WHERE a.UserId = @UserId AND a.IsPractice = 1 AND a.SubmittedAt IS NULL
""";
            clearItems.Parameters.AddWithValue("@UserId", userId);
            await clearItems.ExecuteNonQueryAsync();
        }

        await using (var clearAttempts = connection.CreateCommand())
        {
            clearAttempts.Transaction = transaction;
            clearAttempts.CommandText = "DELETE FROM QuizAttempts WHERE UserId = @UserId AND IsPractice = 1 AND SubmittedAt IS NULL";
            clearAttempts.Parameters.AddWithValue("@UserId", userId);
            await clearAttempts.ExecuteNonQueryAsync();
        }

        var module = paper.Select(item => item.ModuleCode).Distinct(StringComparer.Ordinal).Count() == 1 ? paper[0].ModuleCode : null;
        var attemptId = await InsertAttemptAsync(connection, transaction, userId, module, true, null, paper);
        await transaction.CommitAsync();
        return attemptId;
    }

    private async Task<int> InsertAttemptAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int userId,
        string? moduleCode,
        bool practice,
        int? minutes,
        IReadOnlyList<QuestionSnapshot> paper)
    {
        int attemptId;
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
INSERT INTO QuizAttempts(UserId, ModuleCode, IsPractice, StartedAt, DeadlineAt, SubmittedAt, Score, MaxScore, CorrectCount, QuestionCount)
OUTPUT INSERTED.Id
VALUES (
    @UserId, @Module, @Practice, SYSUTCDATETIME(),
    CASE WHEN @Minutes IS NULL THEN NULL ELSE DATEADD(minute, @Minutes, SYSUTCDATETIME()) END,
    NULL, 0, @MaxScore, 0, @Count)
""";
            command.Parameters.AddWithValue("@UserId", userId);
            command.Parameters.AddWithValue("@Module", (object?)moduleCode ?? DBNull.Value);
            command.Parameters.AddWithValue("@Practice", practice);
            AddOptionalInt(command, "@Minutes", minutes);
            command.Parameters.AddWithValue("@MaxScore", paper.Sum(item => item.Score));
            command.Parameters.AddWithValue("@Count", paper.Count);
            attemptId = Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        var order = 0;
        foreach (var question in paper)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
INSERT INTO QuizAttemptItems(
    AttemptId, QuestionId, SortOrder, ModuleCode, Stem, QuestionType, Score, Explanation, ImagePath, OptionsJson, SelectedKeys, Awarded, IsCorrect)
VALUES (
    @AttemptId, @QuestionId, @SortOrder, @Module, @Stem, @Type, @Score, @Explanation, @Image, @Options, N'', 0, 0)
""";
            command.Parameters.AddWithValue("@AttemptId", attemptId);
            command.Parameters.AddWithValue("@QuestionId", question.QuestionId);
            command.Parameters.AddWithValue("@SortOrder", order++);
            command.Parameters.AddWithValue("@Module", question.ModuleCode);
            command.Parameters.AddWithValue("@Stem", question.Stem);
            command.Parameters.AddWithValue("@Type", question.QuestionType);
            command.Parameters.AddWithValue("@Score", question.Score);
            command.Parameters.AddWithValue("@Explanation", question.Explanation);
            command.Parameters.AddWithValue("@Image", (object?)question.ImagePath ?? DBNull.Value);
            command.Parameters.AddWithValue("@Options", JsonSerializer.Serialize(question.Choices, JsonOptions));
            await command.ExecuteNonQueryAsync();
        }

        return attemptId;
    }

    private async Task GradeAsync(SqlConnection connection, SqlTransaction? transaction, CurrentUser user, int attemptId, int? itemId, IEnumerable<string>? keys)
    {
        var ownTransaction = transaction is null;
        transaction ??= (SqlTransaction)await connection.BeginTransactionAsync();
        try
        {
            AttemptHead? head;
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
SELECT IsPractice, SubmittedAt FROM QuizAttempts WITH (UPDLOCK, HOLDLOCK)
WHERE Id = @Id AND UserId = @UserId
""";
                command.Parameters.AddWithValue("@Id", attemptId);
                command.Parameters.AddWithValue("@UserId", user.Id);
                await using var reader = await command.ExecuteReaderAsync();
                if (!await reader.ReadAsync())
                {
                    if (ownTransaction)
                    {
                        await transaction.RollbackAsync();
                    }

                    return;
                }

                head = new AttemptHead(
                    attemptId,
                    user.Id,
                    null,
                    reader.GetBoolean(0),
                    DateTime.UtcNow,
                    null,
                    reader.IsDBNull(1) ? null : ReadTime(reader, 1),
                    0,
                    0,
                    0,
                    0);
            }

            if (head.SubmittedAt is not null)
            {
                if (ownTransaction)
                {
                    await transaction.CommitAsync();
                }

                return;
            }

            if (itemId is int current)
            {
                await using var save = connection.CreateCommand();
                save.Transaction = transaction;
                save.CommandText = "UPDATE QuizAttemptItems SET SelectedKeys = @Keys WHERE Id = @ItemId AND AttemptId = @AttemptId";
                save.Parameters.AddWithValue("@Keys", QuizRules.JoinKeys(keys));
                save.Parameters.AddWithValue("@ItemId", current);
                save.Parameters.AddWithValue("@AttemptId", attemptId);
                await save.ExecuteNonQueryAsync();
            }

            var items = new List<AttemptItem>();
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
SELECT Id, QuestionId, ModuleCode, Stem, QuestionType, Score, Explanation, ImagePath, OptionsJson, SelectedKeys
FROM QuizAttemptItems WHERE AttemptId = @AttemptId ORDER BY SortOrder
""";
                command.Parameters.AddWithValue("@AttemptId", attemptId);
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    items.Add(new AttemptItem(
                        reader.GetInt32(0),
                        reader.GetInt32(1),
                        0,
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetString(4),
                        reader.GetInt32(5),
                        reader.GetString(6),
                        reader.IsDBNull(7) ? null : reader.GetString(7),
                        reader.GetString(8),
                        reader.GetString(9),
                        0,
                        false));
                }
            }

            var score = 0;
            var correctCount = 0;
            foreach (var item in items)
            {
                var choices = ReadChoices(item.OptionsJson);
                var awarded = QuizRules.Award(choices.Where(choice => choice.Correct).Select(choice => choice.Key), [item.SelectedKeys], item.Score);
                var correct = awarded > 0;
                score += awarded;
                if (correct)
                {
                    correctCount++;
                }

                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = "UPDATE QuizAttemptItems SET Awarded = @Awarded, IsCorrect = @Correct WHERE Id = @Id";
                update.Parameters.AddWithValue("@Awarded", awarded);
                update.Parameters.AddWithValue("@Correct", correct);
                update.Parameters.AddWithValue("@Id", item.Id);
                await update.ExecuteNonQueryAsync();

                var change = QuizRules.WrongBookChangeFor(head.IsPractice, correct);
                if (change == WrongBookChange.Remove)
                {
                    await using var remove = connection.CreateCommand();
                    remove.Transaction = transaction;
                    remove.CommandText = "DELETE FROM QuizWrongItems WHERE UserId = @UserId AND QuestionId = @QuestionId";
                    remove.Parameters.AddWithValue("@UserId", user.Id);
                    remove.Parameters.AddWithValue("@QuestionId", item.QuestionId);
                    await remove.ExecuteNonQueryAsync();
                }
                else if (change == WrongBookChange.Upsert)
                {
                    await using var upsert = connection.CreateCommand();
                    upsert.Transaction = transaction;
                    upsert.CommandText = """
DELETE FROM QuizWrongItems WHERE UserId = @UserId AND QuestionId = @QuestionId;
INSERT INTO QuizWrongItems(UserId, QuestionId, ModuleCode, Stem, QuestionType, Score, Explanation, ImagePath, OptionsJson, SelectedKeys, UpdatedAt)
VALUES (@UserId, @QuestionId, @Module, @Stem, @Type, @Score, @Explanation, @Image, @Options, @Selected, SYSUTCDATETIME());
""";
                    upsert.Parameters.AddWithValue("@UserId", user.Id);
                    upsert.Parameters.AddWithValue("@QuestionId", item.QuestionId);
                    upsert.Parameters.AddWithValue("@Module", item.ModuleCode);
                    upsert.Parameters.AddWithValue("@Stem", item.Stem);
                    upsert.Parameters.AddWithValue("@Type", item.QuestionType);
                    upsert.Parameters.AddWithValue("@Score", item.Score);
                    upsert.Parameters.AddWithValue("@Explanation", item.Explanation);
                    upsert.Parameters.AddWithValue("@Image", (object?)item.ImagePath ?? DBNull.Value);
                    upsert.Parameters.AddWithValue("@Options", item.OptionsJson);
                    upsert.Parameters.AddWithValue("@Selected", item.SelectedKeys);
                    await upsert.ExecuteNonQueryAsync();
                }
            }

            await using (var finish = connection.CreateCommand())
            {
                finish.Transaction = transaction;
                finish.CommandText = """
UPDATE QuizAttempts
SET SubmittedAt = SYSUTCDATETIME(), Score = @Score, CorrectCount = @Correct, QuestionCount = @Count, MaxScore = @Max
WHERE Id = @Id AND SubmittedAt IS NULL
""";
                finish.Parameters.AddWithValue("@Score", score);
                finish.Parameters.AddWithValue("@Correct", correctCount);
                finish.Parameters.AddWithValue("@Count", items.Count);
                finish.Parameters.AddWithValue("@Max", items.Sum(item => item.Score));
                finish.Parameters.AddWithValue("@Id", attemptId);
                await finish.ExecuteNonQueryAsync();
            }

            if (ownTransaction)
            {
                await transaction.CommitAsync();
            }
        }
        catch
        {
            if (ownTransaction)
            {
                await transaction.RollbackAsync();
            }

            throw;
        }
    }

    private async Task<List<QuizModuleCard>> ReadModulesAsync(SqlConnection connection, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT m.Code, m.Name, m.SortOrder, m.DrawMode, m.SampleCount, m.DurationMinutes, m.IsOpen,
       CASE WHEN m.Code = N'mixed'
            THEN (SELECT COUNT(1) FROM QuizQuestions q WHERE q.IsPublished = 1 AND q.ModuleCode IN (N'vision', N'programming', N'hardware'))
            ELSE (SELECT COUNT(1) FROM QuizQuestions q WHERE q.ModuleCode = m.Code AND q.IsPublished = 1)
       END,
       CASE WHEN m.Code = N'mixed'
            THEN (SELECT MAX(a.Score) FROM QuizAttempts a WHERE a.UserId = @UserId AND a.ModuleCode = N'mixed' AND a.IsPractice = 0 AND a.SubmittedAt IS NOT NULL)
            ELSE (SELECT MAX(s.ModuleScore) FROM (
                SELECT SUM(i.Awarded) AS ModuleScore
                FROM QuizAttempts a
                JOIN QuizAttemptItems i ON i.AttemptId = a.Id
                WHERE a.UserId = @UserId AND a.IsPractice = 0 AND a.SubmittedAt IS NOT NULL AND i.ModuleCode = m.Code
                GROUP BY a.Id
            ) s)
       END,
       (SELECT TOP 1 a.Id FROM QuizAttempts a WHERE a.UserId = @UserId AND a.ModuleCode = m.Code AND a.IsPractice = 0 AND a.SubmittedAt IS NOT NULL ORDER BY a.SubmittedAt DESC, a.Id DESC),
       (SELECT TOP 1 a.Id FROM QuizAttempts a WHERE a.UserId = @UserId AND a.ModuleCode = m.Code AND a.IsPractice = 0 AND a.SubmittedAt IS NULL ORDER BY a.StartedAt DESC, a.Id DESC)
FROM QuizModules m
ORDER BY m.SortOrder, m.Code
""";
        command.Parameters.AddWithValue("@UserId", userId);
        var list = new List<QuizModuleCard>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new QuizModuleCard(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.GetBoolean(6),
                reader.GetInt32(7),
                reader.IsDBNull(8) ? null : reader.GetInt32(8),
                reader.IsDBNull(9) ? null : reader.GetInt32(9),
                reader.IsDBNull(10) ? null : reader.GetInt32(10)));
        }

        return list;
    }

    private async Task<IReadOnlyList<RankRow>> ReadRanksAsync(SqlConnection connection, string board)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
;WITH ModuleAttemptScores AS (
    SELECT a.UserId, i.ModuleCode, a.SubmittedAt, SUM(i.Awarded) AS Score
    FROM QuizAttempts a
    JOIN QuizAttemptItems i ON i.AttemptId = a.Id
    WHERE a.IsPractice = 0
      AND a.SubmittedAt IS NOT NULL
      AND i.ModuleCode IN (N'vision', N'programming', N'hardware')
    GROUP BY a.UserId, i.ModuleCode, a.Id, a.SubmittedAt
),
ModuleBest AS (
    SELECT UserId, ModuleCode, MAX(Score) AS BestScore
    FROM ModuleAttemptScores
    GROUP BY UserId, ModuleCode
),
ModuleBestAchieved AS (
    SELECT s.UserId, s.ModuleCode, b.BestScore AS Score, MIN(s.SubmittedAt) AS Achieved
    FROM ModuleAttemptScores s
    JOIN ModuleBest b
      ON b.UserId = s.UserId AND b.ModuleCode = s.ModuleCode AND b.BestScore = s.Score
    GROUP BY s.UserId, s.ModuleCode, b.BestScore
)
SELECT u.Id, u.UserName, u.DisplayName, u.AvatarHue,
       ISNULL(v.Score, 0), v.Achieved,
       ISNULL(p.Score, 0), p.Achieved,
       ISNULL(h.Score, 0), h.Achieved
FROM Users u
LEFT JOIN ModuleBestAchieved v ON v.UserId = u.Id AND v.ModuleCode = N'vision'
LEFT JOIN ModuleBestAchieved p ON p.UserId = u.Id AND p.ModuleCode = N'programming'
LEFT JOIN ModuleBestAchieved h ON h.UserId = u.Id AND h.ModuleCode = N'hardware'
WHERE u.IsActive = 1
""";
        var people = new List<RankInput>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var userName = reader.GetString(1);
            people.Add(new RankInput(
                reader.GetInt32(0),
                userName,
                reader.GetString(2),
                reader.IsDBNull(3) ? AvatarTheme.HueFor(userName) : reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetInt32(6),
                reader.GetInt32(8),
                reader.IsDBNull(5) ? null : ReadTime(reader, 5),
                reader.IsDBNull(7) ? null : ReadTime(reader, 7),
                reader.IsDBNull(9) ? null : ReadTime(reader, 9)));
        }

        return QuizRules.Rank(people, board);
    }

    private static async Task<Dictionary<string, int>> ReadWrongCountsAsync(SqlConnection connection, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ModuleCode, COUNT(1) FROM QuizWrongItems WHERE UserId = @UserId GROUP BY ModuleCode";
        command.Parameters.AddWithValue("@UserId", userId);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            counts[reader.GetString(0)] = reader.GetInt32(1);
        }

        return counts;
    }

    private static async Task<Dictionary<string, int>> ReadSubmissionCountsAsync(SqlConnection connection, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status, COUNT(1) FROM QuizSubmissions WHERE UserId = @UserId GROUP BY Status";
        command.Parameters.AddWithValue("@UserId", userId);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            counts[reader.GetString(0)] = reader.GetInt32(1);
        }

        return counts;
    }

    private async Task<List<QuestionSnapshot>> ReadPublishedAsync(SqlConnection connection, string moduleCode)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT q.Id, q.ModuleCode, q.Stem, q.QuestionType, q.Score, q.Explanation, q.ImagePath,
       o.OptionKey, o.Body, o.IsCorrect, o.SortOrder
FROM QuizQuestions q
JOIN QuizOptions o ON o.QuestionId = q.Id
WHERE q.ModuleCode = @Module AND q.IsPublished = 1
ORDER BY q.Id, o.SortOrder, o.Id
""";
        command.Parameters.AddWithValue("@Module", moduleCode);
        return await ReadSnapshotsAsync(command);
    }

    private async Task<List<QuestionSnapshot>> ReadAllPublishedAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT q.Id, q.ModuleCode, q.Stem, q.QuestionType, q.Score, q.Explanation, q.ImagePath,
       o.OptionKey, o.Body, o.IsCorrect, o.SortOrder
FROM QuizQuestions q
JOIN QuizOptions o ON o.QuestionId = q.Id
WHERE q.IsPublished = 1 AND q.ModuleCode IN (N'vision', N'programming', N'hardware')
ORDER BY q.Id, o.SortOrder, o.Id
""";
        return await ReadSnapshotsAsync(command);
    }

    private async Task<List<QuestionSnapshot>> ReadWrongSnapshotsAsync(SqlConnection connection, int userId, int? questionId, string? moduleCode)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT QuestionId, ModuleCode, Stem, QuestionType, Score, Explanation, ImagePath, OptionsJson, SelectedKeys, UpdatedAt
FROM QuizWrongItems
WHERE UserId = @UserId
  AND (@QuestionId IS NULL OR QuestionId = @QuestionId)
  AND (@Module IS NULL OR ModuleCode = @Module)
ORDER BY UpdatedAt DESC, QuestionId DESC
""";
        command.Parameters.AddWithValue("@UserId", userId);
        AddOptionalInt(command, "@QuestionId", questionId);
        command.Parameters.AddWithValue("@Module", (object?)moduleCode ?? DBNull.Value);
        var list = new List<QuestionSnapshot>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new QuestionSnapshot(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                ReadChoices(reader.GetString(7)),
                reader.GetString(8),
                ReadTime(reader, 9),
                reader.GetString(7)));
        }

        return list;
    }

    private static async Task<List<QuestionSnapshot>> ReadSnapshotsAsync(SqlCommand command)
    {
        var map = new Dictionary<int, QuestionSnapshot>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt32(0);
            if (!map.TryGetValue(id, out var snapshot))
            {
                snapshot = new QuestionSnapshot(
                    id,
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetInt32(4),
                    reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    [],
                    "",
                    DateTime.UtcNow);
                map[id] = snapshot;
            }

            snapshot.Choices.Add(new QuizChoice(reader.GetString(7), reader.GetString(8), reader.GetBoolean(9)));
        }

        return map.Values.ToList();
    }

    private static async Task<int?> FindOpenAttemptAsync(SqlConnection connection, SqlTransaction transaction, int userId, string moduleCode)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
SELECT TOP 1 Id FROM QuizAttempts WITH (UPDLOCK, HOLDLOCK)
WHERE UserId = @UserId AND ModuleCode = @Module AND IsPractice = 0 AND SubmittedAt IS NULL
ORDER BY StartedAt DESC, Id DESC
""";
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@Module", moduleCode);
        var value = await command.ExecuteScalarAsync();
        return value is int id ? id : null;
    }

    private static async Task<DateTime?> ReadDeadlineAsync(SqlConnection connection, int attemptId, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DeadlineAt FROM QuizAttempts WHERE Id = @Id AND UserId = @UserId AND SubmittedAt IS NULL";
        command.Parameters.AddWithValue("@Id", attemptId);
        command.Parameters.AddWithValue("@UserId", userId);
        var value = await command.ExecuteScalarAsync();
        return value is DateTime time ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : null;
    }

    private static async Task<AttemptHead?> ReadAttemptHeadAsync(SqlConnection connection, int attemptId, int userId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, UserId, ModuleCode, IsPractice, StartedAt, DeadlineAt, SubmittedAt, Score, MaxScore, CorrectCount, QuestionCount
FROM QuizAttempts WHERE Id = @Id AND UserId = @UserId
""";
        command.Parameters.AddWithValue("@Id", attemptId);
        command.Parameters.AddWithValue("@UserId", userId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new AttemptHead(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetBoolean(3),
            ReadTime(reader, 4),
            reader.IsDBNull(5) ? null : ReadTime(reader, 5),
            reader.IsDBNull(6) ? null : ReadTime(reader, 6),
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.GetInt32(9),
            reader.GetInt32(10));
    }

    private static async Task<List<int>> ReadAttemptQuestionIdsAsync(SqlConnection connection, int attemptId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT QuestionId FROM QuizAttemptItems WHERE AttemptId = @Id ORDER BY SortOrder";
        command.Parameters.AddWithValue("@Id", attemptId);
        var ids = new List<int>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetInt32(0));
        }

        return ids;
    }

    private static async Task<List<AttemptItem>> ReadItemsAsync(SqlConnection connection, int attemptId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, QuestionId, SortOrder, ModuleCode, Stem, QuestionType, Score, Explanation, ImagePath, OptionsJson, SelectedKeys, Awarded, IsCorrect
FROM QuizAttemptItems WHERE AttemptId = @Id ORDER BY SortOrder, Id
""";
        command.Parameters.AddWithValue("@Id", attemptId);
        var items = new List<AttemptItem>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            items.Add(new AttemptItem(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetInt32(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.GetString(9),
                reader.GetString(10),
                reader.GetInt32(11),
                reader.GetBoolean(12)));
        }

        return items;
    }

    private static QuestionSnapshot OrderOptions(QuestionSnapshot question)
    {
        var ordered = QuizRules.OrderChoices(question.Choices);
        question.Choices.Clear();
        question.Choices.AddRange(ordered);
        return question;
    }

    private static List<QuizChoice> ReadChoices(string json)
    {
        try
        {
            return QuizRules.OrderChoices(JsonSerializer.Deserialize<List<QuizChoice>>(json, JsonOptions) ?? []);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static QuizRankView ToView(RankRow row, bool isMe) => new(
        row.Rank,
        row.UserId,
        row.UserName,
        row.DisplayName,
        row.AvatarHue,
        row.Score,
        row.Vision,
        row.Programming,
        row.Hardware,
        row.Gap,
        row.AchievedAt,
        isMe);

    private static DateTime ReadTime(SqlDataReader reader, int ordinal)
        => DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc);

    private static void AddOptionalInt(SqlCommand command, string name, int? value)
    {
        var parameter = command.Parameters.Add(name, System.Data.SqlDbType.Int);
        parameter.Value = (object?)value ?? DBNull.Value;
    }

    internal static string? SafeImage(string? path)
        => !string.IsNullOrWhiteSpace(path) && path.StartsWith("/uploads/quiz/", StringComparison.Ordinal) && !path.Contains("..", StringComparison.Ordinal)
            ? path
            : null;

    private sealed class QuestionSnapshot(
        int questionId,
        string moduleCode,
        string stem,
        string questionType,
        int score,
        string explanation,
        string? imagePath,
        IEnumerable<QuizChoice> choices,
        string selectedKeys,
        DateTime updatedAt,
        string optionsJson = "")
    {
        public int QuestionId { get; } = questionId;
        public string ModuleCode { get; } = moduleCode;
        public string Stem { get; } = stem;
        public string QuestionType { get; } = questionType;
        public int Score { get; } = score;
        public string Explanation { get; } = explanation;
        public string? ImagePath { get; } = imagePath;
        public List<QuizChoice> Choices { get; } = choices.ToList();
        public string SelectedKeys { get; } = selectedKeys;
        public DateTime UpdatedAt { get; } = updatedAt;
        public string OptionsJson { get; } = optionsJson;
    }

    private sealed record AttemptHead(
        int Id,
        int UserId,
        string? ModuleCode,
        bool IsPractice,
        DateTime StartedAt,
        DateTime? DeadlineAt,
        DateTime? SubmittedAt,
        int Score,
        int MaxScore,
        int CorrectCount,
        int QuestionCount);

    private sealed record AttemptItem(
        int Id,
        int QuestionId,
        int SortOrder,
        string ModuleCode,
        string Stem,
        string QuestionType,
        int Score,
        string Explanation,
        string? ImagePath,
        string OptionsJson,
        string SelectedKeys,
        int Awarded,
        bool IsCorrect);
}
