using System.Text;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.Data.SqlClient;
using WebSystem.Data;

namespace WebSystem.Services;

/// <summary>
/// 工作台核心业务服务，涵盖在线表格读写导出、论坛发帖评论、@提及与消息通知
/// </summary>
public sealed class WorkspaceService(AppDb db)
{
    public async Task<IReadOnlyList<DocumentSummary>> GetDocumentsAsync(CurrentUser user)
        => await SearchDocumentsAsync(user, null, null, null, null, null);

    public async Task<IReadOnlyList<DocumentSummary>> SearchDocumentsAsync(CurrentUser user, string? q, string? creator, string? tag, DateTime? from, DateTime? to)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        var permissionSelect = """
CAST(CASE WHEN @IsAdmin = 1 OR d.CreatedBy = @UserId OR ISNULL(p.CanEdit, 0) = 1 THEN 1 ELSE 0 END AS bit)
""";
        var deletePermissionSelect = "CAST(CASE WHEN @IsAdmin = 1 OR d.CreatedBy = @UserId THEN 1 ELSE 0 END AS bit)";
        command.CommandText = $"""
SELECT d.Id, d.Title, d.UpdatedAt, {permissionSelect}, d.Tags, u.DisplayName, d.CreatedAt, d.CreatedBy, {deletePermissionSelect}
FROM Documents d
JOIN Users u ON u.Id = d.CreatedBy
LEFT JOIN DocumentPermissions p ON p.DocumentId = d.Id AND p.UserId = @UserId
WHERE (@Q IS NULL OR d.Title LIKE @LikeQ)
  AND (@Creator IS NULL OR u.DisplayName LIKE @LikeCreator OR u.UserName LIKE @LikeCreator)
  AND (@Tag IS NULL OR d.Tags LIKE @LikeTag)
  AND (@From IS NULL OR d.CreatedAt >= @From)
  AND (@To IS NULL OR d.CreatedAt < @To)
ORDER BY d.UpdatedAt DESC
""";
        command.Parameters.AddWithValue("@UserId", user.Id);
        command.Parameters.AddWithValue("@IsAdmin", user.IsAdmin);
        command.Parameters.AddWithValue("@Q", string.IsNullOrWhiteSpace(q) ? DBNull.Value : q.Trim());
        command.Parameters.AddWithValue("@LikeQ", $"%{q?.Trim()}%");
        command.Parameters.AddWithValue("@Creator", string.IsNullOrWhiteSpace(creator) ? DBNull.Value : creator.Trim());
        command.Parameters.AddWithValue("@LikeCreator", $"%{creator?.Trim()}%");
        command.Parameters.AddWithValue("@Tag", string.IsNullOrWhiteSpace(tag) ? DBNull.Value : tag.Trim());
        command.Parameters.AddWithValue("@LikeTag", $"%{tag?.Trim()}%");
        command.Parameters.AddWithValue("@From", from.HasValue ? DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Local).ToUniversalTime() : DBNull.Value);
        command.Parameters.AddWithValue("@To", to.HasValue ? DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime() : DBNull.Value);
        var documents = await ReadDocumentsAsync(command);
        if (documents.Count == 0)
        {
            return documents;
        }

        var editorsByDoc = await LoadDocumentEditorsAsync(connection, documents);
        return documents
            .Select(doc => doc with { Editors = editorsByDoc.TryGetValue(doc.Id, out var list) ? list : [] })
            .ToList();
    }

    public async Task<bool> DeleteDocumentAsync(int documentId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        command.CommandText = user.IsAdmin
            ? "SELECT COUNT(1) FROM Documents WHERE Id = @DocumentId"
            : "SELECT COUNT(1) FROM Documents WHERE Id = @DocumentId AND CreatedBy = @UserId";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@UserId", user.Id);

        if (Convert.ToInt32(await command.ExecuteScalarAsync()) == 0)
        {
            await transaction.RollbackAsync();
            return false;
        }

        command.CommandText = """
DELETE FROM DocumentCells WHERE DocumentId = @DocumentId;
DELETE FROM DocumentMentions WHERE DocumentId = @DocumentId;
DELETE FROM DocumentPermissions WHERE DocumentId = @DocumentId;
DELETE FROM Notifications WHERE DocumentId = @DocumentId;
IF OBJECT_ID(N'DocumentWorkbookContent', N'U') IS NOT NULL
   AND COL_LENGTH(N'DocumentWorkbookContent', N'DocumentId') IS NOT NULL
BEGIN
    EXEC sp_executesql
        N'DELETE FROM DocumentWorkbookContent WHERE DocumentId = @DocumentId;',
        N'@DocumentId int',
        @DocumentId = @DocumentId;
END
DELETE FROM Documents WHERE Id = @DocumentId;
""";
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<int> CreateDocumentAsync(string title, string tags, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
INSERT INTO Documents(Title, Tags, CreatedBy)
OUTPUT INSERTED.Id
VALUES(@Title, @Tags, @UserId)
""";
        command.Parameters.AddWithValue("@Title", title.Trim());
        command.Parameters.AddWithValue("@Tags", tags.Trim());
        command.Parameters.AddWithValue("@UserId", user.Id);
        var id = Convert.ToInt32(await command.ExecuteScalarAsync());

        command.CommandText = """
INSERT INTO DocumentPermissions(DocumentId, UserId, CanEdit)
VALUES(@DocumentId, @UserId, 1)
""";
        command.Parameters.AddWithValue("@DocumentId", id);
        await command.ExecuteNonQueryAsync();
        return id;
    }

    public async Task<string?> GetDocumentTitleAsync(int documentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Title FROM Documents WHERE Id = @DocumentId";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        var value = await command.ExecuteScalarAsync();
        return value == DBNull.Value ? null : Convert.ToString(value);
    }

    public async Task<bool> DocumentExistsAsync(int documentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(1) FROM Documents WHERE Id = @DocumentId";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
    }

    public async Task<bool> RenameDocumentAsync(int documentId, string title)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
UPDATE Documents
SET Title = @Title, UpdatedAt = SYSUTCDATETIME()
WHERE Id = @DocumentId
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@Title", title.Trim());
        return await command.ExecuteNonQueryAsync() > 0;
    }

    public async Task<bool> CanManageDocumentInvitesAsync(int documentId, CurrentUser user)
    {
        if (!user.IsAdmin)
        {
            await using var connection = db.OpenConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(1) FROM Documents WHERE Id = @DocumentId AND CreatedBy = @UserId";
            command.Parameters.AddWithValue("@DocumentId", documentId);
            command.Parameters.AddWithValue("@UserId", user.Id);
            return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
        }

        return await DocumentExistsAsync(documentId);
    }

    public async Task<IReadOnlyList<DocumentCollaborator>> GetDocumentCollaboratorsAsync(int documentId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT TOP 500 u.Id, u.UserName, u.DisplayName,
       CAST(CASE WHEN u.Role = N'Admin' OR u.Id = d.CreatedBy OR ISNULL(p.CanEdit, 0) = 1 THEN 1 ELSE 0 END AS bit) AS CanEdit,
       CAST(CASE WHEN u.Role = N'Admin' THEN 1 ELSE 0 END AS bit) AS IsAdmin,
       CAST(CASE WHEN u.Id = d.CreatedBy THEN 1 ELSE 0 END AS bit) AS IsCreator,
       u.AvatarHue
FROM Users u
JOIN Documents d ON d.Id = @DocumentId
LEFT JOIN DocumentPermissions p ON p.DocumentId = d.Id AND p.UserId = u.Id
WHERE u.IsActive = 1 AND u.Id <> @UserId
ORDER BY CanEdit DESC, u.DisplayName, u.UserName
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@UserId", user.Id);

        var collaborators = new List<DocumentCollaborator>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            collaborators.Add(new DocumentCollaborator(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3),
                reader.GetBoolean(4),
                reader.GetBoolean(5),
                reader.GetInt32(6)));
        }

        return collaborators;
    }

    public async Task<IReadOnlyList<DocumentEditorBadge>> GetDocumentEditorsAsync(int documentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT u.Id, u.UserName, u.DisplayName, u.AvatarHue,
       CAST(CASE WHEN u.Id = d.CreatedBy THEN 1 ELSE 0 END AS bit) AS IsCreator
FROM Documents d
JOIN Users u ON u.IsActive = 1
LEFT JOIN DocumentPermissions p ON p.DocumentId = d.Id AND p.UserId = u.Id AND p.CanEdit = 1
WHERE d.Id = @DocumentId AND (u.Id = d.CreatedBy OR p.UserId IS NOT NULL)
ORDER BY IsCreator DESC, u.DisplayName, u.UserName
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);

        var editors = new List<DocumentEditorBadge>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            editors.Add(new DocumentEditorBadge(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetBoolean(4)));
        }

        return editors;
    }

    public async Task<int> InviteDocumentEditorsAsync(int documentId, IReadOnlyList<int> invitedUserIds, CurrentUser user)
    {
        if (!await CanManageDocumentInvitesAsync(documentId, user))
        {
            return -1;
        }

        var distinctUserIds = invitedUserIds
            .Where(id => id > 0 && id != user.Id)
            .Distinct()
            .Take(200)
            .ToArray();

        if (distinctUserIds.Length == 0)
        {
            return 0;
        }

        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;

        var invitedCount = 0;
        foreach (var targetUserId in distinctUserIds)
        {
            command.Parameters.Clear();
            command.CommandText = """
DECLARE @WasNew bit = 0;

IF EXISTS (SELECT 1 FROM Users WHERE Id = @TargetUserId AND IsActive = 1 AND Id <> @UserId)
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM DocumentPermissions
        WHERE DocumentId = @DocumentId
          AND UserId = @TargetUserId
          AND CanEdit = 1
    )
    BEGIN
        SET @WasNew = 1;
    END

    MERGE DocumentPermissions AS target
    USING (SELECT @DocumentId AS DocumentId, @TargetUserId AS UserId) AS source
    ON target.DocumentId = source.DocumentId AND target.UserId = source.UserId
    WHEN MATCHED THEN UPDATE SET CanEdit = 1
    WHEN NOT MATCHED THEN INSERT(DocumentId, UserId, CanEdit) VALUES(source.DocumentId, source.UserId, 1);

    IF @WasNew = 1
    BEGIN
        INSERT INTO Notifications(UserId, ActorId, PostId, CommentId, ParentCommentId, DocumentId, Kind)
        VALUES(@TargetUserId, @UserId, NULL, NULL, NULL, @DocumentId, N'document_invite');
    END
END

SELECT CAST(@WasNew AS int);
""";
            command.Parameters.AddWithValue("@DocumentId", documentId);
            command.Parameters.AddWithValue("@UserId", user.Id);
            command.Parameters.AddWithValue("@TargetUserId", targetUserId);
            invitedCount += Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        await transaction.CommitAsync();
        return invitedCount;
    }

    public async Task<(int Invited, int Revoked)> SyncDocumentEditorsAsync(
        int documentId,
        IReadOnlyList<int> managedUserIds,
        IReadOnlyList<int> editorUserIds,
        CurrentUser user)
    {
        if (!await CanManageDocumentInvitesAsync(documentId, user))
        {
            return (-1, 0);
        }

        var managed = managedUserIds
            .Where(id => id > 0 && id != user.Id)
            .Distinct()
            .Take(500)
            .ToArray();
        var editors = editorUserIds.Where(id => id > 0).ToHashSet();
        var invited = await InviteDocumentEditorsAsync(documentId, managed.Where(editors.Contains).ToArray(), user);
        if (invited < 0)
        {
            return (-1, 0);
        }

        var revoked = 0;
        await using var connection = db.OpenConnection();
        foreach (var targetUserId in managed.Where(id => !editors.Contains(id)))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
UPDATE DocumentPermissions
SET CanEdit = 0
WHERE DocumentId = @DocumentId
  AND UserId = @TargetUserId
  AND CanEdit = 1
  AND NOT EXISTS (SELECT 1 FROM Documents d WHERE d.Id = @DocumentId AND d.CreatedBy = @TargetUserId)
  AND NOT EXISTS (SELECT 1 FROM Users u WHERE u.Id = @TargetUserId AND u.Role = N'Admin');
""";
            command.Parameters.AddWithValue("@DocumentId", documentId);
            command.Parameters.AddWithValue("@TargetUserId", targetUserId);
            revoked += await command.ExecuteNonQueryAsync();
        }

        return (invited, revoked);
    }

    public async Task<IReadOnlyList<DocumentCell>> GetCellsAsync(int documentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT RowNo, ColNo, Value FROM DocumentCells WHERE DocumentId = @DocumentId";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        var cells = new List<DocumentCell>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            cells.Add(new DocumentCell(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2)));
        }

        return cells;
    }

    public async Task<IReadOnlyList<DocumentMentionSummary>> GetDocumentMentionsAsync(int documentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT m.Id, m.DocumentId, m.SheetIndex, m.RowNo, m.ColNo,
       u.Id, u.UserName, u.DisplayName, ISNULL(u.AvatarHue, ABS(CHECKSUM(u.UserName) % 360)) AS AvatarHue
FROM DocumentMentions m
JOIN Users u ON u.Id = m.MentionedUserId
WHERE m.DocumentId = @DocumentId
ORDER BY m.SheetIndex, m.RowNo, m.ColNo, u.DisplayName
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);

        var mentions = new List<DocumentMentionSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            mentions.Add(new DocumentMentionSummary(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetInt32(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetInt32(8)));
        }

        return mentions;
    }

    public async Task<bool> CanEditDocumentAsync(int documentId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT
    CAST(CASE WHEN d.CreatedBy = @UserId THEN 1 ELSE 0 END AS bit),
    CAST(CASE WHEN EXISTS (
        SELECT 1 FROM DocumentPermissions p
        WHERE p.DocumentId = d.Id AND p.UserId = @UserId AND p.CanEdit = 1
    ) THEN 1 ELSE 0 END AS bit)
FROM Documents d
WHERE d.Id = @DocumentId
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return DocumentAccess.CanEdit(false, user.IsAdmin, false, false);
        }

        return DocumentAccess.CanEdit(true, user.IsAdmin, reader.GetBoolean(0), reader.GetBoolean(1));
    }

    public async Task SaveCellAsync(int documentId, int rowNo, int colNo, string value, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
MERGE DocumentCells AS target
USING (SELECT @DocumentId AS DocumentId, @RowNo AS RowNo, @ColNo AS ColNo) AS source
ON target.DocumentId = source.DocumentId AND target.RowNo = source.RowNo AND target.ColNo = source.ColNo
WHEN MATCHED THEN UPDATE SET Value = @Value, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
WHEN NOT MATCHED THEN INSERT(DocumentId, RowNo, ColNo, Value, UpdatedBy) VALUES(@DocumentId, @RowNo, @ColNo, @Value, @UserId);
UPDATE Documents SET UpdatedAt = SYSUTCDATETIME() WHERE Id = @DocumentId;
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@RowNo", rowNo);
        command.Parameters.AddWithValue("@ColNo", colNo);
        command.Parameters.AddWithValue("@Value", value);
        command.Parameters.AddWithValue("@UserId", user.Id);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<string?> GetWorkbookJsonAsync(int documentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ContentJson FROM Documents WHERE Id = @DocumentId";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        var value = await command.ExecuteScalarAsync();
        return value == DBNull.Value ? null : Convert.ToString(value);
    }

    public async Task SaveWorkbookJsonAsync(
        int documentId,
        string contentJson,
        CurrentUser user,
        IReadOnlyList<DocumentMentionDraft>? mentions = null)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        command.CommandText = """
UPDATE Documents
SET ContentJson = @ContentJson, UpdatedAt = SYSUTCDATETIME()
WHERE Id = @DocumentId
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@ContentJson", contentJson);
        await command.ExecuteNonQueryAsync();

        await SyncDocumentMentionsAsync(connection, (SqlTransaction)transaction, documentId, mentions ?? [], user);
        await transaction.CommitAsync();
    }

    private static async Task SyncDocumentMentionsAsync(
        SqlConnection connection,
        SqlTransaction transaction,
        int documentId,
        IReadOnlyList<DocumentMentionDraft> mentions,
        CurrentUser user)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
SELECT SheetIndex, RowNo, ColNo, MentionedUserId
FROM DocumentMentions
WHERE DocumentId = @DocumentId
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);

        var existing = new HashSet<string>(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                existing.Add(MentionKey(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)));
            }
        }

        command.Parameters.Clear();
        command.CommandText = "DELETE FROM DocumentMentions WHERE DocumentId = @DocumentId";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        await command.ExecuteNonQueryAsync();

        var normalized = mentions
            .Where(item => item.UserId > 0 && item.Row >= 0 && item.Column >= 0 && item.SheetIndex >= 0)
            .GroupBy(item => MentionKey(item.SheetIndex, item.Row, item.Column, item.UserId))
            .Select(group => group.First())
            .Take(500)
            .ToList();

        foreach (var mention in normalized)
        {
            command.Parameters.Clear();
            command.CommandText = """
IF EXISTS (SELECT 1 FROM Users WHERE Id = @MentionedUserId AND IsActive = 1)
BEGIN
    INSERT INTO DocumentMentions(DocumentId, SheetIndex, RowNo, ColNo, MentionedUserId, MentionedBy)
    VALUES(@DocumentId, @SheetIndex, @RowNo, @ColNo, @MentionedUserId, @MentionedBy);
END
""";
            command.Parameters.AddWithValue("@DocumentId", documentId);
            command.Parameters.AddWithValue("@SheetIndex", mention.SheetIndex);
            command.Parameters.AddWithValue("@RowNo", mention.Row);
            command.Parameters.AddWithValue("@ColNo", mention.Column);
            command.Parameters.AddWithValue("@MentionedUserId", mention.UserId);
            command.Parameters.AddWithValue("@MentionedBy", user.Id);
            await command.ExecuteNonQueryAsync();

            if (mention.UserId == user.Id || existing.Contains(MentionKey(mention.SheetIndex, mention.Row, mention.Column, mention.UserId)))
            {
                continue;
            }

            command.Parameters.Clear();
            command.CommandText = """
IF EXISTS (SELECT 1 FROM Users WHERE Id = @MentionedUserId AND IsActive = 1 AND Id <> @UserId)
   AND NOT EXISTS (
       SELECT 1
       FROM Notifications
       WHERE UserId = @MentionedUserId
         AND ActorId = @UserId
         AND DocumentId = @DocumentId
         AND Kind = N'document_mention'
   )
BEGIN
    INSERT INTO Notifications(UserId, ActorId, PostId, CommentId, ParentCommentId, DocumentId, Kind)
    VALUES(@MentionedUserId, @UserId, NULL, NULL, NULL, @DocumentId, N'document_mention');
END
""";
            command.Parameters.AddWithValue("@DocumentId", documentId);
            command.Parameters.AddWithValue("@UserId", user.Id);
            command.Parameters.AddWithValue("@MentionedUserId", mention.UserId);
            await command.ExecuteNonQueryAsync();
        }

        static string MentionKey(int sheetIndex, int row, int column, int userId)
            => $"{sheetIndex}:{row}:{column}:{userId}";
    }

    public async Task<byte[]> ExportSpreadsheetXmlAsync(int documentId)
    {
        var workbookJson = await GetWorkbookJsonAsync(documentId);
        if (!string.IsNullOrWhiteSpace(workbookJson))
        {
            var workbookBytes = TryExportWorkbookJson(workbookJson);
            if (workbookBytes is not null)
            {
                return workbookBytes;
            }
        }

        var cells = await GetCellsAsync(documentId);
        var lookup = cells.ToDictionary(x => (x.RowNo, x.ColNo), x => x.Value);
        var html = SpreadsheetXmlEncoder;
        var builder = new StringBuilder();
        builder.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        builder.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        builder.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
        builder.AppendLine("<Worksheet ss:Name=\"共享表格\"><Table>");
        for (var r = 1; r <= 40; r++)
        {
            builder.AppendLine("<Row>");
            for (var c = 1; c <= 12; c++)
            {
                lookup.TryGetValue((r, c), out var value);
                builder.Append("<Cell><Data ss:Type=\"String\">");
                builder.Append(html.Encode(value ?? ""));
                builder.AppendLine("</Data></Cell>");
            }
            builder.AppendLine("</Row>");
        }
        builder.AppendLine("</Table></Worksheet></Workbook>");
        return ToSpreadsheetBytes(builder);
    }

    private static byte[]? TryExportWorkbookJson(string workbookJson)
    {
        try
        {
            using var document = JsonDocument.Parse(workbookJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0)
            {
                return null;
            }

            return ExportWorkbookJson(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static byte[] ExportWorkbookJson(JsonElement workbook)
    {
        var html = SpreadsheetXmlEncoder;
        var worksheetBuilder = new StringBuilder();
        var builder = new StringBuilder();
        var usedSheetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var styleRegistry = new SpreadsheetStyleRegistry();

        var sheetPosition = 0;
        foreach (var sheet in workbook.EnumerateArray())
        {
            if (sheet.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            sheetPosition++;
            AppendWorksheetXml(worksheetBuilder, html, sheet, sheetPosition, usedSheetNames, styleRegistry);
        }

        builder.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        builder.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        builder.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
        AppendWorkbookStylesXml(builder, html, styleRegistry);
        builder.Append(worksheetBuilder);
        builder.AppendLine("</Workbook>");
        return ToSpreadsheetBytes(builder);
    }

    private static readonly HtmlEncoder SpreadsheetXmlEncoder = HtmlEncoder.Create(UnicodeRanges.All);

    private static byte[] ToSpreadsheetBytes(StringBuilder builder)
    {
        var payload = Encoding.UTF8.GetBytes(builder.ToString());
        var preamble = Encoding.UTF8.GetPreamble();
        var bytes = new byte[preamble.Length + payload.Length];
        preamble.CopyTo(bytes, 0);
        payload.CopyTo(bytes, preamble.Length);
        return bytes;
    }

    private static void AppendWorkbookStylesXml(StringBuilder builder, HtmlEncoder html, SpreadsheetStyleRegistry styleRegistry)
    {
        builder.AppendLine("<Styles>");
        builder.AppendLine("<Style ss:ID=\"Default\" ss:Name=\"Normal\"><Alignment ss:Vertical=\"Bottom\" /></Style>");
        foreach (var (id, style) in styleRegistry.Styles)
        {
            builder.Append("<Style ss:ID=\"");
            builder.Append(id);
            builder.AppendLine("\">");

            if (style.HasAlignment)
            {
                builder.Append("<Alignment");
                if (!string.IsNullOrWhiteSpace(style.HorizontalAlignment))
                {
                    builder.Append(" ss:Horizontal=\"");
                    builder.Append(style.HorizontalAlignment);
                    builder.Append('"');
                }

                if (!string.IsNullOrWhiteSpace(style.VerticalAlignment))
                {
                    builder.Append(" ss:Vertical=\"");
                    builder.Append(style.VerticalAlignment);
                    builder.Append('"');
                }

                if (style.WrapText)
                {
                    builder.Append(" ss:WrapText=\"1\"");
                }

                builder.AppendLine(" />");
            }

            if (style.HasFont)
            {
                builder.Append("<Font");
                if (!string.IsNullOrWhiteSpace(style.FontColor))
                {
                    builder.Append(" ss:Color=\"");
                    builder.Append(style.FontColor);
                    builder.Append('"');
                }

                if (style.Bold)
                {
                    builder.Append(" ss:Bold=\"1\"");
                }

                if (style.Italic)
                {
                    builder.Append(" ss:Italic=\"1\"");
                }

                if (style.Underline)
                {
                    builder.Append(" ss:Underline=\"Single\"");
                }

                if (style.FontSize is not null)
                {
                    builder.Append(" ss:Size=\"");
                    builder.Append(style.FontSize.Value.ToString("0.##", CultureInfo.InvariantCulture));
                    builder.Append('"');
                }

                if (!string.IsNullOrWhiteSpace(style.FontName))
                {
                    builder.Append(" ss:FontName=\"");
                    builder.Append(html.Encode(style.FontName));
                    builder.Append('"');
                }

                builder.AppendLine(" />");
            }

            if (!string.IsNullOrWhiteSpace(style.BackgroundColor))
            {
                builder.Append("<Interior ss:Color=\"");
                builder.Append(style.BackgroundColor);
                builder.AppendLine("\" ss:Pattern=\"Solid\" />");
            }

            builder.AppendLine("</Style>");
        }
        builder.AppendLine("</Styles>");
    }

    private static void AppendWorksheetXml(
        StringBuilder builder,
        HtmlEncoder html,
        JsonElement sheet,
        int sheetPosition,
        HashSet<string> usedSheetNames,
        SpreadsheetStyleRegistry styleRegistry)
    {
        var sheetName = GetUniqueWorksheetName(ReadWorksheetName(sheet, sheetPosition), usedSheetNames);
        var values = new Dictionary<(int Row, int Col), SpreadsheetCell>();
        var maxRow = 1;
        var maxCol = 1;

        if (sheet.TryGetProperty("celldata", out var celldata) && celldata.ValueKind == JsonValueKind.Array)
        {
            foreach (var cell in celldata.EnumerateArray())
            {
                if (cell.ValueKind != JsonValueKind.Object
                    || !cell.TryGetProperty("r", out var rElement)
                    || !cell.TryGetProperty("c", out var cElement)
                    || !TryReadNonNegativeInt32(rElement, out var rawRow)
                    || !TryReadNonNegativeInt32(cElement, out var rawCol))
                {
                    continue;
                }

                var row = rawRow + 1;
                var col = rawCol + 1;
                var value = cell.TryGetProperty("v", out var vElement) ? ReadLuckysheetCell(vElement) : new SpreadsheetCell("", default);
                values[(row, col)] = value;
                maxRow = Math.Max(maxRow, row);
                maxCol = Math.Max(maxCol, col);
            }
        }
        else if (sheet.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Array)
        {
            var rowIndex = 0;
            foreach (var rowElement in dataElement.EnumerateArray())
            {
                rowIndex++;
                if (rowElement.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var colIndex = 0;
                foreach (var cellElement in rowElement.EnumerateArray())
                {
                    colIndex++;
                    var value = ReadLuckysheetCell(cellElement);
                    if (!string.IsNullOrEmpty(value.Text) || !string.IsNullOrWhiteSpace(value.Formula) || !value.Style.IsDefault)
                    {
                        values[(rowIndex, colIndex)] = value;
                        maxRow = Math.Max(maxRow, rowIndex);
                        maxCol = Math.Max(maxCol, colIndex);
                    }
                }
            }
        }

        maxRow = Math.Max(maxRow, 40);
        maxCol = Math.Max(maxCol, 12);
        builder.Append("<Worksheet ss:Name=\"");
        builder.Append(html.Encode(sheetName));
        builder.AppendLine("\"><Table>");
        for (var r = 1; r <= maxRow; r++)
        {
            builder.AppendLine("<Row>");
            for (var c = 1; c <= maxCol; c++)
            {
                values.TryGetValue((r, c), out var value);
                var styleId = styleRegistry.GetStyleId(value.Style);
                builder.Append("<Cell");
                if (!string.IsNullOrEmpty(styleId))
                {
                    builder.Append(" ss:StyleID=\"");
                    builder.Append(styleId);
                    builder.Append('"');
                }

                if (!string.IsNullOrWhiteSpace(value.Formula))
                {
                    builder.Append(" ss:Formula=\"");
                    builder.Append(html.Encode(value.Formula));
                    builder.Append('"');
                }

                builder.Append("><Data ss:Type=\"");
                builder.Append(value.IsNumber ? "Number" : "String");
                builder.Append("\">");
                builder.Append(html.Encode(value.Text ?? ""));
                builder.AppendLine("</Data></Cell>");
            }
            builder.AppendLine("</Row>");
        }
        builder.AppendLine("</Table></Worksheet>");
    }

    private static string ReadWorksheetName(JsonElement sheet, int sheetPosition)
        => sheet.TryGetProperty("name", out var nameElement)
            ? SanitizeWorksheetName(nameElement.GetString(), sheetPosition)
            : SanitizeWorksheetName(null, sheetPosition);

    private static string SanitizeWorksheetName(string? name, int sheetPosition)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? $"Sheet{sheetPosition}" : name.Trim();
        foreach (var invalid in new[] { ':', '\\', '/', '?', '*', '[', ']' })
        {
            clean = clean.Replace(invalid, '_');
        }

        clean = clean.Trim('\'').Trim();
        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = $"Sheet{sheetPosition}";
        }

        return clean.Length > 31 ? clean[..31] : clean;
    }

    private static string GetUniqueWorksheetName(string sheetName, HashSet<string> usedNames)
    {
        if (usedNames.Add(sheetName))
        {
            return sheetName;
        }

        var baseName = sheetName.Length > 28 ? sheetName[..28] : sheetName;
        for (var index = 2; ; index++)
        {
            var suffix = $"_{index}";
            var candidateBase = baseName.Length + suffix.Length > 31
                ? baseName[..(31 - suffix.Length)]
                : baseName;
            var candidate = $"{candidateBase}{suffix}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }
        }
    }

    private static SpreadsheetCell ReadLuckysheetCell(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return new SpreadsheetCell(JsonScalarText(element), default, null, element.ValueKind == JsonValueKind.Number);
        }

        var formula = ReadStringProperty(element, "f")?.Trim();
        if (!string.IsNullOrWhiteSpace(formula) && !formula.StartsWith('='))
        {
            formula = "=" + formula;
        }

        var text = GetLuckysheetCellText(element);
        var isNumber = element.TryGetProperty("v", out var valueElement)
            && valueElement.ValueKind == JsonValueKind.Number
            && text == valueElement.GetRawText();
        return new SpreadsheetCell(text, GetLuckysheetCellStyle(element), string.IsNullOrWhiteSpace(formula) ? null : formula, isNumber);
    }

    private static bool TryReadNonNegativeInt32(JsonElement element, out int value)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value) && value >= 0)
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.String
            && int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value >= 0)
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static string GetLuckysheetCellText(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Null || element.ValueKind == JsonValueKind.Undefined)
        {
            return "";
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return JsonScalarText(element);
        }

        if (element.TryGetProperty("m", out var mElement) && mElement.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
        {
            var mText = JsonScalarText(mElement);
            if (!string.IsNullOrEmpty(mText))
            {
                return mText;
            }
        }

        if (element.TryGetProperty("v", out var vElement) && vElement.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
        {
            var vText = JsonScalarText(vElement);
            if (!string.IsNullOrEmpty(vText))
            {
                return vText;
            }
        }

        if (element.TryGetProperty("ct", out var ctElement)
            && ctElement.ValueKind == JsonValueKind.Object
            && ctElement.TryGetProperty("s", out var runs)
            && runs.ValueKind == JsonValueKind.Array)
        {
            var inline = new StringBuilder();
            foreach (var run in runs.EnumerateArray())
            {
                if (run.ValueKind == JsonValueKind.Object
                    && run.TryGetProperty("v", out var runValue)
                    && runValue.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined)
                {
                    inline.Append(JsonScalarText(runValue));
                }
            }

            if (inline.Length > 0)
            {
                return inline.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
            }
        }

        return "";
    }

    private static string JsonScalarText(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "TRUE",
        JsonValueKind.False => "FALSE",
        _ => ""
    };

    private static SpreadsheetCellStyle GetLuckysheetCellStyle(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        return new SpreadsheetCellStyle(
            NormalizeExcelColor(ReadStringProperty(element, "bg")),
            NormalizeExcelColor(ReadStringProperty(element, "fc")),
            ReadBooleanProperty(element, "bl"),
            ReadBooleanProperty(element, "it"),
            ReadBooleanProperty(element, "un"),
            ReadDoubleProperty(element, "fs"),
            ReadHorizontalAlignment(element),
            ReadVerticalAlignment(element),
            ReadWrapText(element),
            ReadFontName(element));
    }

    private static string? ReadStringProperty(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var property) && property.ValueKind != JsonValueKind.Null
            ? property.ToString()
            : null;

    private static bool ReadBooleanProperty(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return false;
        }

        return property.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => property.TryGetInt32(out var value) && value != 0,
            JsonValueKind.String => property.GetString() is { } value
                && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase)),
            _ => false
        };
    }

    private static double? ReadDoubleProperty(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property))
        {
            return null;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var number))
        {
            return number;
        }

        return property.ValueKind == JsonValueKind.String
            && double.TryParse(property.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static string? ReadHorizontalAlignment(JsonElement element)
    {
        if (!element.TryGetProperty("ht", out var property))
        {
            return null;
        }

        var value = property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : property.ToString();
        return value switch
        {
            "0" => "Center",
            "1" => "Left",
            "2" => "Right",
            _ => null
        };
    }

    private static string? ReadVerticalAlignment(JsonElement element)
    {
        if (!element.TryGetProperty("vt", out var property))
        {
            return null;
        }

        var value = property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : property.ToString();
        return value switch
        {
            "0" => "Center",
            "1" => "Top",
            "2" => "Bottom",
            _ => null
        };
    }

    private static bool ReadWrapText(JsonElement element)
    {
        if (!element.TryGetProperty("tb", out var property))
        {
            return false;
        }

        var value = property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : property.ToString();
        return value is "1" or "2";
    }

    private static string? ReadFontName(JsonElement element)
    {
        var value = ReadStringProperty(element, "ff");
        return value switch
        {
            "0" => "Times New Roman",
            "1" => "Arial",
            "2" => "Tahoma",
            "3" => "Verdana",
            _ => string.IsNullOrWhiteSpace(value) ? null : value
        };
    }

    private static string? NormalizeExcelColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return null;
        }

        var clean = color.Trim();
        if (clean.StartsWith('#'))
        {
            var hex = clean[1..];
            if (hex.Length == 3)
            {
                hex = string.Concat(hex.Select(ch => $"{ch}{ch}"));
            }

            return hex.Length == 6 && hex.All(Uri.IsHexDigit)
                ? $"#{hex.ToUpperInvariant()}"
                : null;
        }

        if (clean.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && clean.EndsWith(')'))
        {
            var parts = clean[4..^1]
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(part => int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                    ? Math.Clamp(value, 0, 255)
                    : (int?)null)
                .ToArray();
            return parts.Length == 3 && parts.All(part => part.HasValue)
                ? $"#{parts[0]!.Value:X2}{parts[1]!.Value:X2}{parts[2]!.Value:X2}"
                : null;
        }

        return null;
    }

    private readonly record struct SpreadsheetCell(string Text, SpreadsheetCellStyle Style, string? Formula = null, bool IsNumber = false);

    private readonly record struct SpreadsheetCellStyle(
        string? BackgroundColor,
        string? FontColor,
        bool Bold,
        bool Italic,
        bool Underline,
        double? FontSize,
        string? HorizontalAlignment,
        string? VerticalAlignment,
        bool WrapText,
        string? FontName)
    {
        public bool IsDefault =>
            string.IsNullOrWhiteSpace(BackgroundColor)
            && string.IsNullOrWhiteSpace(FontColor)
            && !Bold
            && !Italic
            && !Underline
            && FontSize is null
            && string.IsNullOrWhiteSpace(HorizontalAlignment)
            && string.IsNullOrWhiteSpace(VerticalAlignment)
            && !WrapText
            && string.IsNullOrWhiteSpace(FontName);

        public bool HasAlignment =>
            !string.IsNullOrWhiteSpace(HorizontalAlignment)
            || !string.IsNullOrWhiteSpace(VerticalAlignment)
            || WrapText;

        public bool HasFont =>
            !string.IsNullOrWhiteSpace(FontColor)
            || Bold
            || Italic
            || Underline
            || FontSize is not null
            || !string.IsNullOrWhiteSpace(FontName);
    }

    private sealed class SpreadsheetStyleRegistry
    {
        private readonly Dictionary<SpreadsheetCellStyle, string> styles = [];

        public IEnumerable<(string Id, SpreadsheetCellStyle Style)> Styles
            => styles.Select(item => (item.Value, item.Key));

        public string? GetStyleId(SpreadsheetCellStyle style)
        {
            if (style.IsDefault)
            {
                return null;
            }

            if (!styles.TryGetValue(style, out var id))
            {
                id = $"s{styles.Count + 1}";
                styles.Add(style, id);
            }

            return id;
        }
    }

    // 论坛帖子检索、发帖评论与互动接口
    public async Task<IReadOnlyList<PostSummary>> SearchPostsAsync(string? query, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = string.IsNullOrWhiteSpace(query)
            ? """
SELECT TOP 50 p.Id, p.Title, p.Body, p.ImagePath, p.CreatedAt, u.DisplayName,
       ISNULL(u.AvatarHue, ABS(CHECKSUM(u.UserName) % 360)) AS AvatarHue,
       (SELECT COUNT(1) FROM Comments c WHERE c.PostId = p.Id) AS CommentCount,
       (SELECT COUNT(1) FROM PostLikes l WHERE l.PostId = p.Id) AS LikeCount,
       CAST(CASE WHEN EXISTS(SELECT 1 FROM PostLikes l WHERE l.PostId = p.Id AND l.UserId = @UserId) THEN 1 ELSE 0 END AS bit) AS LikedByCurrentUser,
       p.CreatedBy
FROM Posts p JOIN Users u ON u.Id = p.CreatedBy
ORDER BY p.CreatedAt DESC
"""
            : """
SELECT TOP 50 p.Id, p.Title, p.Body, p.ImagePath, p.CreatedAt, u.DisplayName,
       ISNULL(u.AvatarHue, ABS(CHECKSUM(u.UserName) % 360)) AS AvatarHue,
       (SELECT COUNT(1) FROM Comments c WHERE c.PostId = p.Id) AS CommentCount,
       (SELECT COUNT(1) FROM PostLikes l WHERE l.PostId = p.Id) AS LikeCount,
       CAST(CASE WHEN EXISTS(SELECT 1 FROM PostLikes l WHERE l.PostId = p.Id AND l.UserId = @UserId) THEN 1 ELSE 0 END AS bit) AS LikedByCurrentUser,
       p.CreatedBy
FROM Posts p JOIN Users u ON u.Id = p.CreatedBy
WHERE p.Title LIKE @Query OR p.Body LIKE @Query
ORDER BY p.CreatedAt DESC
""";
        command.Parameters.AddWithValue("@UserId", user.Id);
        command.Parameters.AddWithValue("@Query", $"%{query}%");
        var posts = new List<PostSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            posts.Add(new PostSummary(reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetDateTime(4),
                reader.GetString(5), reader.GetInt32(6), reader.GetInt32(7), reader.GetInt32(8),
                reader.GetBoolean(9), reader.GetInt32(10), [], null));
        }

        var enriched = new List<PostSummary>(posts.Count);
        foreach (var post in posts)
        {
            enriched.Add(post with
            {
                Attachments = await GetPostAttachmentsAsync(connection, post.Id, post.ImagePath),
                Poll = await GetPostPollAsync(connection, post.Id, user.Id)
            });
        }

        return enriched;
    }

    public async Task<IReadOnlyList<MentionUser>> GetMentionableUsersAsync(CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT TOP 200 Id, UserName, DisplayName, ISNULL(AvatarHue, ABS(CHECKSUM(UserName) % 360)) AS AvatarHue
FROM Users
WHERE IsActive = 1
ORDER BY DisplayName, UserName
""";

        var users = new List<MentionUser>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            users.Add(new MentionUser(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3)));
        }

        return users;
    }

    public async Task<IReadOnlyList<AnnouncementSummary>> GetAnnouncementsAsync(int take = 5)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT TOP (@Take) a.Id, a.Title, a.Body, a.CreatedAt, a.UpdatedAt, u.DisplayName
FROM Announcements a
JOIN Users u ON u.Id = a.CreatedBy
ORDER BY a.UpdatedAt DESC, a.Id DESC
""";
        command.Parameters.AddWithValue("@Take", Math.Clamp(take, 1, 20));

        var announcements = new List<AnnouncementSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            announcements.Add(new AnnouncementSummary(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(5),
                reader.GetDateTime(3),
                reader.GetDateTime(4),
                []));
        }
        await reader.DisposeAsync();

        for (var index = 0; index < announcements.Count; index++)
        {
            announcements[index] = announcements[index] with
            {
                Attachments = await GetAnnouncementAttachmentsAsync(connection, announcements[index].Id)
            };
        }

        return announcements;
    }

    public async Task<int> CreatePostAsync(
        string title,
        string body,
        IReadOnlyList<PostAttachmentDraft> attachments,
        PostPollDraft? poll,
        CurrentUser user,
        IReadOnlyList<int>? mentionedUserIds = null)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        var primaryImage = attachments.FirstOrDefault(x => x.DisplayKind == "image")?.StoredPath;
        command.CommandText = "INSERT INTO Posts(Title, Body, ImagePath, CreatedBy) OUTPUT INSERTED.Id VALUES(@Title, @Body, @ImagePath, @UserId)";
        command.Parameters.AddWithValue("@Title", title);
        command.Parameters.AddWithValue("@Body", body);
        command.Parameters.AddWithValue("@ImagePath", (object?)primaryImage ?? DBNull.Value);
        command.Parameters.AddWithValue("@UserId", user.Id);
        var postId = Convert.ToInt32(await command.ExecuteScalarAsync());

        for (var index = 0; index < attachments.Count; index++)
        {
            var attachment = attachments[index];
            command.Parameters.Clear();
            command.CommandText = """
INSERT INTO PostAttachments(PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder, InlineLanguage)
VALUES(@PostId, @FileName, @StoredPath, @ContentType, @FileSize, @DisplayKind, @SortOrder, @InlineLanguage)
""";
            command.Parameters.AddWithValue("@PostId", postId);
            command.Parameters.AddWithValue("@FileName", attachment.FileName);
            command.Parameters.AddWithValue("@StoredPath", attachment.StoredPath);
            command.Parameters.AddWithValue("@ContentType", attachment.ContentType);
            command.Parameters.AddWithValue("@FileSize", attachment.FileSize);
            command.Parameters.AddWithValue("@DisplayKind", attachment.DisplayKind);
            command.Parameters.AddWithValue("@SortOrder", index);
            command.Parameters.AddWithValue("@InlineLanguage", (object?)attachment.InlineLanguage ?? DBNull.Value);
            await command.ExecuteNonQueryAsync();
        }

        if (poll is not null && poll.Options.Count >= 2)
        {
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO PostPolls(PostId, EndsAt) VALUES(@PostId, @EndsAt)";
            command.Parameters.AddWithValue("@PostId", postId);
            command.Parameters.AddWithValue("@EndsAt", poll.EndsAt.HasValue ? poll.EndsAt.Value : DBNull.Value);
            await command.ExecuteNonQueryAsync();

            for (var index = 0; index < poll.Options.Count; index++)
            {
                command.Parameters.Clear();
                command.CommandText = "INSERT INTO PostPollOptions(PostId, OptionText, SortOrder) VALUES(@PostId, @OptionText, @SortOrder)";
                command.Parameters.AddWithValue("@PostId", postId);
                command.Parameters.AddWithValue("@OptionText", poll.Options[index]);
                command.Parameters.AddWithValue("@SortOrder", index);
                await command.ExecuteNonQueryAsync();
            }
        }

        var distinctMentionedUserIds = mentionedUserIds?
            .Where(id => id > 0 && id != user.Id)
            .Distinct()
            .Take(50)
            .ToArray() ?? [];

        foreach (var mentionedUserId in distinctMentionedUserIds)
        {
            command.Parameters.Clear();
            command.CommandText = """
IF EXISTS (SELECT 1 FROM Users WHERE Id = @MentionedUserId AND IsActive = 1 AND Id <> @UserId)
   AND NOT EXISTS (
       SELECT 1
       FROM Notifications
       WHERE UserId = @MentionedUserId
         AND ActorId = @UserId
         AND PostId = @PostId
         AND Kind = N'post_mention'
   )
BEGIN
    INSERT INTO Notifications(UserId, ActorId, PostId, CommentId, ParentCommentId, DocumentId, Kind)
    VALUES(@MentionedUserId, @UserId, @PostId, NULL, NULL, NULL, N'post_mention');
END
""";
            command.Parameters.AddWithValue("@PostId", postId);
            command.Parameters.AddWithValue("@UserId", user.Id);
            command.Parameters.AddWithValue("@MentionedUserId", mentionedUserId);
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return postId;
    }

    public async Task<(PostSummary Post, IReadOnlyList<CommentSummary> Comments)?> GetPostAsync(int id, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var postCommand = connection.CreateCommand();
        postCommand.CommandText = """
SELECT p.Id, p.Title, p.Body, p.ImagePath, p.CreatedAt, u.DisplayName,
       ISNULL(u.AvatarHue, ABS(CHECKSUM(u.UserName) % 360)) AS AvatarHue,
       (SELECT COUNT(1) FROM Comments c WHERE c.PostId = p.Id) AS CommentCount,
       (SELECT COUNT(1) FROM PostLikes l WHERE l.PostId = p.Id) AS LikeCount,
       CAST(CASE WHEN EXISTS(SELECT 1 FROM PostLikes l WHERE l.PostId = p.Id AND l.UserId = @UserId) THEN 1 ELSE 0 END AS bit) AS LikedByCurrentUser,
       p.CreatedBy
FROM Posts p JOIN Users u ON u.Id = p.CreatedBy
WHERE p.Id = @PostId
""";
        postCommand.Parameters.AddWithValue("@PostId", id);
        postCommand.Parameters.AddWithValue("@UserId", user.Id);
        PostSummary? post = null;
        await using (var postReader = await postCommand.ExecuteReaderAsync())
        {
            if (await postReader.ReadAsync())
            {
                post = new PostSummary(postReader.GetInt32(0), postReader.GetString(1), postReader.GetString(2),
                    postReader.IsDBNull(3) ? null : postReader.GetString(3), postReader.GetDateTime(4),
                    postReader.GetString(5), postReader.GetInt32(6), postReader.GetInt32(7), postReader.GetInt32(8),
                    postReader.GetBoolean(9), postReader.GetInt32(10), [], null);
            }
        }

        if (post is null)
        {
            return null;
        }

        post = post with
        {
            Attachments = await GetPostAttachmentsAsync(connection, post.Id, post.ImagePath),
            Poll = await GetPostPollAsync(connection, post.Id, user.Id)
        };

        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT c.Id, c.Body, c.CreatedAt, u.DisplayName,
       ISNULL(u.AvatarHue, ABS(CHECKSUM(u.UserName) % 360)) AS AvatarHue,
       c.CreatedBy, c.ParentCommentId,
       (SELECT COUNT(1) FROM CommentLikes l WHERE l.CommentId = c.Id) AS LikeCount,
       CAST(CASE WHEN EXISTS(SELECT 1 FROM CommentLikes l WHERE l.CommentId = c.Id AND l.UserId = @UserId) THEN 1 ELSE 0 END AS bit) AS LikedByCurrentUser
FROM Comments c JOIN Users u ON u.Id = c.CreatedBy
WHERE c.PostId = @PostId
ORDER BY c.CreatedAt
""";
        command.Parameters.AddWithValue("@PostId", id);
        command.Parameters.AddWithValue("@UserId", user.Id);
        var comments = new List<CommentSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            comments.Add(new CommentSummary(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetDateTime(2),
                reader.GetString(3),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6),
                reader.GetInt32(7),
                reader.GetBoolean(8),
                0,
                []));
        }
        await reader.DisposeAsync();

        var attachmentLookup = await GetCommentAttachmentsAsync(connection, id);
        comments = comments
            .Select(comment => comment with
            {
                Attachments = attachmentLookup.TryGetValue(comment.Id, out var attachments)
                    ? attachments
                    : []
            })
            .ToList();

        return (post, FlattenComments(comments));
    }

    public async Task AddCommentAsync(
        int postId,
        string body,
        CurrentUser user,
        int? parentCommentId = null,
        IReadOnlyList<CommentAttachmentDraft>? attachments = null,
        IReadOnlyList<int>? mentionedUserIds = null)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        command.CommandText = """
IF @ParentCommentId IS NULL OR EXISTS(SELECT 1 FROM Comments WHERE Id = @ParentCommentId AND PostId = @PostId)
BEGIN
    INSERT INTO Comments(PostId, ParentCommentId, Body, CreatedBy)
    OUTPUT INSERTED.Id
    VALUES(@PostId, @ParentCommentId, @Body, @UserId);
END
ELSE
BEGIN
    SELECT CAST(NULL AS int);
END
""";
        command.Parameters.AddWithValue("@PostId", postId);
        command.Parameters.AddWithValue("@Body", body);
        command.Parameters.AddWithValue("@UserId", user.Id);
        command.Parameters.AddWithValue("@ParentCommentId", parentCommentId.HasValue ? parentCommentId.Value : DBNull.Value);
        var value = await command.ExecuteScalarAsync();
        if (value is null || value == DBNull.Value)
        {
            await transaction.RollbackAsync();
            return;
        }

        var commentId = Convert.ToInt32(value);
        if (attachments is not null)
        {
            for (var index = 0; index < attachments.Count; index++)
            {
                var attachment = attachments[index];
                command.Parameters.Clear();
                command.CommandText = """
INSERT INTO CommentAttachments(CommentId, PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder, InlineLanguage)
VALUES(@CommentId, @PostId, @FileName, @StoredPath, @ContentType, @FileSize, @DisplayKind, @SortOrder, @InlineLanguage)
""";
                command.Parameters.AddWithValue("@CommentId", commentId);
                command.Parameters.AddWithValue("@PostId", postId);
                command.Parameters.AddWithValue("@FileName", attachment.FileName);
                command.Parameters.AddWithValue("@StoredPath", attachment.StoredPath);
                command.Parameters.AddWithValue("@ContentType", attachment.ContentType);
                command.Parameters.AddWithValue("@FileSize", attachment.FileSize);
                command.Parameters.AddWithValue("@DisplayKind", attachment.DisplayKind);
                command.Parameters.AddWithValue("@SortOrder", index);
                command.Parameters.AddWithValue("@InlineLanguage", (object?)attachment.InlineLanguage ?? DBNull.Value);
                await command.ExecuteNonQueryAsync();
            }
        }

        command.Parameters.Clear();
        command.CommandText = """
;WITH TargetUsers AS (
    SELECT p.CreatedBy AS UserId, CAST(N'post_comment' AS nvarchar(32)) AS Kind, 2 AS Priority
    FROM Posts p
    WHERE p.Id = @PostId AND p.CreatedBy <> @UserId
    UNION ALL
    SELECT c.CreatedBy AS UserId, CAST(N'comment_reply' AS nvarchar(32)) AS Kind, 1 AS Priority
    FROM Comments c
    WHERE c.Id = @ParentCommentId AND c.CreatedBy <> @UserId
),
DedupedTargets AS (
    SELECT UserId,
           CASE WHEN MIN(Priority) = 1 THEN N'comment_reply' ELSE N'post_comment' END AS Kind
    FROM TargetUsers
    GROUP BY UserId
)
INSERT INTO Notifications(UserId, ActorId, PostId, CommentId, ParentCommentId, Kind)
SELECT UserId, @UserId, @PostId, @CommentId, @ParentCommentId, Kind
FROM DedupedTargets;
""";
        command.Parameters.AddWithValue("@PostId", postId);
        command.Parameters.AddWithValue("@CommentId", commentId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        command.Parameters.AddWithValue("@ParentCommentId", parentCommentId.HasValue ? parentCommentId.Value : DBNull.Value);
        await command.ExecuteNonQueryAsync();

        var distinctMentionedUserIds = mentionedUserIds?
            .Where(id => id > 0 && id != user.Id)
            .Distinct()
            .Take(50)
            .ToArray() ?? [];

        foreach (var mentionedUserId in distinctMentionedUserIds)
        {
            command.Parameters.Clear();
            command.CommandText = """
IF EXISTS (SELECT 1 FROM Users WHERE Id = @MentionedUserId AND IsActive = 1 AND Id <> @UserId)
   AND NOT EXISTS (
       SELECT 1
       FROM Notifications
       WHERE UserId = @MentionedUserId
         AND CommentId = @CommentId
   )
BEGIN
    INSERT INTO Notifications(UserId, ActorId, PostId, CommentId, ParentCommentId, DocumentId, Kind)
    VALUES(@MentionedUserId, @UserId, @PostId, @CommentId, @ParentCommentId, NULL, N'comment_mention');
END
""";
            command.Parameters.AddWithValue("@PostId", postId);
            command.Parameters.AddWithValue("@CommentId", commentId);
            command.Parameters.AddWithValue("@UserId", user.Id);
            command.Parameters.AddWithValue("@ParentCommentId", parentCommentId.HasValue ? parentCommentId.Value : DBNull.Value);
            command.Parameters.AddWithValue("@MentionedUserId", mentionedUserId);
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    public async Task<bool> VotePollAsync(int postId, int optionId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
IF EXISTS (
    SELECT 1
    FROM PostPollOptions o
    JOIN PostPolls p ON p.PostId = o.PostId
    WHERE o.Id = @OptionId
      AND o.PostId = @PostId
      AND (p.EndsAt IS NULL OR p.EndsAt > SYSUTCDATETIME())
)
BEGIN
    MERGE PostPollVotes AS target
    USING (SELECT @PostId AS PostId, @UserId AS UserId) AS source
    ON target.PostId = source.PostId AND target.UserId = source.UserId
    WHEN MATCHED THEN UPDATE SET OptionId = @OptionId, CreatedAt = SYSUTCDATETIME()
    WHEN NOT MATCHED THEN INSERT(PostId, OptionId, UserId) VALUES(@PostId, @OptionId, @UserId);
    SELECT CAST(1 AS bit);
END
ELSE
BEGIN
    SELECT CAST(0 AS bit);
END
""";
        command.Parameters.AddWithValue("@PostId", postId);
        command.Parameters.AddWithValue("@OptionId", optionId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        return Convert.ToBoolean(await command.ExecuteScalarAsync());
    }

    public async Task<bool> TogglePostLikeAsync(int postId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
DECLARE @PostAuthorId int;
SELECT @PostAuthorId = CreatedBy FROM Posts WHERE Id = @PostId;

IF @PostAuthorId IS NULL
BEGIN
    SELECT CAST(0 AS bit);
    RETURN;
END

IF EXISTS (SELECT 1 FROM PostLikes WHERE PostId = @PostId AND UserId = @UserId)
BEGIN
    DELETE FROM PostLikes WHERE PostId = @PostId AND UserId = @UserId;
    SELECT CAST(1 AS bit);
    RETURN;
END

INSERT INTO PostLikes(PostId, UserId)
VALUES(@PostId, @UserId);

IF @PostAuthorId <> @UserId
BEGIN
    IF EXISTS (
        SELECT 1
        FROM Notifications
        WHERE UserId = @PostAuthorId
          AND ActorId = @UserId
          AND PostId = @PostId
          AND Kind = N'post_like'
    )
    BEGIN
        UPDATE Notifications
        SET IsRead = 0,
            CreatedAt = SYSUTCDATETIME(),
            CommentId = NULL,
            ParentCommentId = NULL,
            DocumentId = NULL
        WHERE UserId = @PostAuthorId
          AND ActorId = @UserId
          AND PostId = @PostId
          AND Kind = N'post_like';
    END
    ELSE
    BEGIN
        INSERT INTO Notifications(UserId, ActorId, PostId, CommentId, ParentCommentId, DocumentId, Kind)
        VALUES(@PostAuthorId, @UserId, @PostId, NULL, NULL, NULL, N'post_like');
    END
END

SELECT CAST(1 AS bit);
""";
        command.Parameters.AddWithValue("@PostId", postId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        return Convert.ToBoolean(await command.ExecuteScalarAsync());
    }

    public async Task<bool> ToggleCommentLikeAsync(int commentId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
IF NOT EXISTS (SELECT 1 FROM Comments WHERE Id = @CommentId)
BEGIN
    SELECT CAST(0 AS bit);
    RETURN;
END

IF EXISTS (SELECT 1 FROM CommentLikes WHERE CommentId = @CommentId AND UserId = @UserId)
BEGIN
    DELETE FROM CommentLikes WHERE CommentId = @CommentId AND UserId = @UserId;
    SELECT CAST(1 AS bit);
    RETURN;
END

INSERT INTO CommentLikes(CommentId, UserId)
VALUES(@CommentId, @UserId);

SELECT CAST(1 AS bit);
""";
        command.Parameters.AddWithValue("@CommentId", commentId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        return Convert.ToBoolean(await command.ExecuteScalarAsync());
    }

    public async Task<bool> DeletePostAsync(int postId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
IF EXISTS (SELECT 1 FROM Posts WHERE Id = @PostId AND (CreatedBy = @UserId OR @IsAdmin = 1))
BEGIN
    DELETE FROM PostPollVotes WHERE PostId = @PostId;
    DELETE FROM PostPollOptions WHERE PostId = @PostId;
    DELETE FROM PostPolls WHERE PostId = @PostId;
    DELETE FROM PostLikes WHERE PostId = @PostId;
    DELETE FROM PostAttachments WHERE PostId = @PostId;
    DELETE FROM Notifications WHERE PostId = @PostId;
    DELETE FROM CommentAttachments WHERE PostId = @PostId;
    DELETE FROM CommentLikes WHERE CommentId IN (SELECT Id FROM Comments WHERE PostId = @PostId);
    DELETE FROM Comments WHERE PostId = @PostId;
    DELETE FROM Posts WHERE Id = @PostId;
    SELECT CAST(1 AS bit);
END
ELSE
BEGIN
    SELECT CAST(0 AS bit);
END
""";
        command.Parameters.AddWithValue("@PostId", postId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        command.Parameters.AddWithValue("@IsAdmin", user.IsAdmin ? 1 : 0);
        return Convert.ToBoolean(await command.ExecuteScalarAsync());
    }

    public async Task<bool> DeleteCommentAsync(int commentId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
DECLARE @CommentTree TABLE(Id int PRIMARY KEY);

;WITH CommentTree AS (
    SELECT Id
    FROM Comments
    WHERE Id = @CommentId AND (CreatedBy = @UserId OR @IsAdmin = 1)
    UNION ALL
    SELECT c.Id
    FROM Comments c
    JOIN CommentTree t ON c.ParentCommentId = t.Id
)
INSERT INTO @CommentTree(Id)
SELECT Id FROM CommentTree;

DELETE FROM Notifications
WHERE CommentId IN (SELECT Id FROM @CommentTree);

DELETE FROM CommentAttachments
WHERE CommentId IN (SELECT Id FROM @CommentTree);

DELETE FROM CommentLikes
WHERE CommentId IN (SELECT Id FROM @CommentTree);

DELETE FROM Comments
WHERE Id IN (SELECT Id FROM @CommentTree);
SELECT @@ROWCOUNT;
""";
        command.Parameters.AddWithValue("@CommentId", commentId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        command.Parameters.AddWithValue("@IsAdmin", user.IsAdmin ? 1 : 0);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
    }

    // 消息通知读取、已读标记与清理接口
    public async Task<int> GetUnreadNotificationCountAsync(CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(1) FROM Notifications WHERE UserId = @UserId AND IsRead = 0";
        command.Parameters.AddWithValue("@UserId", user.Id);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    public async Task<IReadOnlyList<NotificationSummary>> GetNotificationsAsync(CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT TOP 80 n.Id, n.Kind, n.IsRead, n.CreatedAt, n.PostId, n.CommentId,
       n.ParentCommentId, actor.DisplayName, ISNULL(p.Title, d.Title) AS SubjectTitle,
       CASE
           WHEN n.Kind IN (N'post_mention', N'post_like') THEN ISNULL(p.Body, N'')
            WHEN n.Kind IN (N'document_invite', N'document_mention') THEN ISNULL(d.Title, N'')
            ELSE ISNULL(c.Body, N'')
        END AS Body,
       n.DocumentId
FROM Notifications n
JOIN Users actor ON actor.Id = n.ActorId
LEFT JOIN Posts p ON p.Id = n.PostId
LEFT JOIN Comments c ON c.Id = n.CommentId
LEFT JOIN Documents d ON d.Id = n.DocumentId
WHERE n.UserId = @UserId
ORDER BY n.CreatedAt DESC, n.Id DESC
""";
        command.Parameters.AddWithValue("@UserId", user.Id);

        var notifications = new List<NotificationSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            notifications.Add(new NotificationSummary(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetBoolean(2),
                reader.GetDateTime(3),
                reader.IsDBNull(4) ? null : reader.GetInt32(4),
                reader.IsDBNull(5) ? null : reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6),
                reader.GetString(7),
                reader.IsDBNull(8) ? "" : reader.GetString(8),
                reader.IsDBNull(9) ? "" : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetInt32(10)));
        }

        return notifications;
    }

    public async Task<bool> DeleteNotificationAsync(int notificationId, CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Notifications WHERE Id = @NotificationId AND UserId = @UserId";
        command.Parameters.AddWithValue("@NotificationId", notificationId);
        command.Parameters.AddWithValue("@UserId", user.Id);
        return await command.ExecuteNonQueryAsync() > 0;
    }

    public async Task DeleteAllNotificationsAsync(CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Notifications WHERE UserId = @UserId";
        command.Parameters.AddWithValue("@UserId", user.Id);
        await command.ExecuteNonQueryAsync();
    }

    public async Task MarkNotificationsReadAsync(CurrentUser user)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
UPDATE Notifications
SET IsRead = 1
WHERE UserId = @UserId AND IsRead = 0
""";
        command.Parameters.AddWithValue("@UserId", user.Id);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<PostAttachment?> GetPostAttachmentAsync(int attachmentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder
FROM PostAttachments
WHERE Id = @AttachmentId
""";
        command.Parameters.AddWithValue("@AttachmentId", attachmentId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new PostAttachment(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5),
            reader.GetString(6),
            reader.GetInt32(7));
    }

    public async Task<IReadOnlyList<PostAttachment>> GetPostImageAttachmentsAsync(int postId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder, InlineLanguage
FROM PostAttachments
WHERE PostId = @PostId AND DisplayKind = N'image'
ORDER BY SortOrder, Id
""";
        command.Parameters.AddWithValue("@PostId", postId);
        return await ReadPostAttachmentsAsync(command);
    }

    public async Task<CommentAttachment?> GetCommentAttachmentAsync(int attachmentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, CommentId, PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder
FROM CommentAttachments
WHERE Id = @AttachmentId
""";
        command.Parameters.AddWithValue("@AttachmentId", attachmentId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return new CommentAttachment(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetInt64(6),
            reader.GetString(7),
            reader.GetInt32(8));
    }

    public async Task<IReadOnlyList<CommentAttachment>> GetCommentImageAttachmentsAsync(int commentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, CommentId, PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder, InlineLanguage
FROM CommentAttachments
WHERE CommentId = @CommentId AND DisplayKind = N'image'
ORDER BY SortOrder, Id
""";
        command.Parameters.AddWithValue("@CommentId", commentId);
        return await ReadCommentAttachmentsAsync(command);
    }

    private static IReadOnlyList<CommentSummary> FlattenComments(IReadOnlyList<CommentSummary> comments)
    {
        var byParent = comments
            .GroupBy(x => x.ParentCommentId ?? 0)
            .ToDictionary(x => x.Key, x => x.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToList());
        var result = new List<CommentSummary>();
        var seen = new HashSet<int>();

        void AddBranch(int parentId, int depth)
        {
            if (!byParent.TryGetValue(parentId, out var children))
            {
                return;
            }

            foreach (var child in children)
            {
                if (!seen.Add(child.Id))
                {
                    continue;
                }

                result.Add(child with { Depth = depth });
                AddBranch(child.Id, depth + 1);
            }
        }

        AddBranch(0, 0);

        foreach (var orphan in comments.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id))
        {
            if (seen.Add(orphan.Id))
            {
                result.Add(orphan with { Depth = 0, ParentCommentId = null });
            }
        }

        return result;
    }

    private static async Task<IReadOnlyList<PostAttachment>> GetPostAttachmentsAsync(SqlConnection connection, int postId, string? legacyImagePath)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder, InlineLanguage
FROM PostAttachments
WHERE PostId = @PostId
ORDER BY SortOrder, Id
""";
        command.Parameters.AddWithValue("@PostId", postId);

        var attachments = (await ReadPostAttachmentsAsync(command)).ToList();

        if (!string.IsNullOrWhiteSpace(legacyImagePath) &&
            attachments.All(x => !string.Equals(x.StoredPath, legacyImagePath, StringComparison.OrdinalIgnoreCase)))
        {
            attachments.Insert(0, new PostAttachment(0, postId, Path.GetFileName(legacyImagePath), legacyImagePath, "image/*", 0, "image", -1));
        }

        return attachments;
    }

    private static async Task<IReadOnlyList<PostAttachment>> ReadPostAttachmentsAsync(SqlCommand command)
    {
        var attachments = new List<PostAttachment>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            attachments.Add(new PostAttachment(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt64(5),
                reader.GetString(6),
                reader.GetInt32(7),
                reader.IsDBNull(8) ? null : reader.GetString(8)));
        }

        return attachments;
    }

    private static async Task<IReadOnlyList<CommentAttachment>> ReadCommentAttachmentsAsync(SqlCommand command)
    {
        var attachments = new List<CommentAttachment>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            attachments.Add(new CommentAttachment(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetInt64(6),
                reader.GetString(7),
                reader.GetInt32(8),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return attachments;
    }

    private static async Task<IReadOnlyList<AnnouncementAttachment>> GetAnnouncementAttachmentsAsync(SqlConnection connection, int announcementId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, AnnouncementId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder
FROM AnnouncementAttachments
WHERE AnnouncementId = @AnnouncementId
ORDER BY SortOrder, Id
""";
        command.Parameters.AddWithValue("@AnnouncementId", announcementId);

        var attachments = new List<AnnouncementAttachment>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            attachments.Add(new AnnouncementAttachment(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt64(5),
                reader.GetString(6),
                reader.GetInt32(7)));
        }

        return attachments;
    }

    private static async Task<Dictionary<int, IReadOnlyList<CommentAttachment>>> GetCommentAttachmentsAsync(SqlConnection connection, int postId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, CommentId, PostId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder, InlineLanguage
FROM CommentAttachments
WHERE PostId = @PostId
ORDER BY CommentId, SortOrder, Id
""";
        command.Parameters.AddWithValue("@PostId", postId);

        var lookup = new Dictionary<int, List<CommentAttachment>>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var attachment = new CommentAttachment(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetInt64(6),
                reader.GetString(7),
                reader.GetInt32(8),
                reader.IsDBNull(9) ? null : reader.GetString(9));

            if (!lookup.TryGetValue(attachment.CommentId, out var attachments))
            {
                attachments = [];
                lookup[attachment.CommentId] = attachments;
            }

            attachments.Add(attachment);
        }

        return lookup.ToDictionary(item => item.Key, item => (IReadOnlyList<CommentAttachment>)item.Value);
    }

    private static async Task<PostPoll?> GetPostPollAsync(SqlConnection connection, int postId, int userId)
    {
        await using var pollCommand = connection.CreateCommand();
        pollCommand.CommandText = "SELECT EndsAt FROM PostPolls WHERE PostId = @PostId";
        pollCommand.Parameters.AddWithValue("@PostId", postId);

        DateTime? endsAt = null;
        var hasPoll = false;
        await using (var reader = await pollCommand.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                hasPoll = true;
                endsAt = reader.IsDBNull(0) ? null : reader.GetDateTime(0);
            }
        }

        if (!hasPoll)
        {
            return null;
        }

        await using var optionCommand = connection.CreateCommand();
        optionCommand.CommandText = """
SELECT o.Id, o.PostId, o.OptionText, o.SortOrder, COUNT(v.UserId) AS VoteCount
FROM PostPollOptions o
LEFT JOIN PostPollVotes v ON v.OptionId = o.Id
WHERE o.PostId = @PostId
GROUP BY o.Id, o.PostId, o.OptionText, o.SortOrder
ORDER BY o.SortOrder, o.Id
""";
        optionCommand.Parameters.AddWithValue("@PostId", postId);
        var options = new List<PostPollOption>();
        await using (var reader = await optionCommand.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                options.Add(new PostPollOption(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetInt32(3), reader.GetInt32(4)));
            }
        }

        await using var voteCommand = connection.CreateCommand();
        voteCommand.CommandText = "SELECT OptionId FROM PostPollVotes WHERE PostId = @PostId AND UserId = @UserId";
        voteCommand.Parameters.AddWithValue("@PostId", postId);
        voteCommand.Parameters.AddWithValue("@UserId", userId);
        var userOptionValue = await voteCommand.ExecuteScalarAsync();
        var userOptionId = userOptionValue is null || userOptionValue == DBNull.Value ? null : (int?)Convert.ToInt32(userOptionValue);
        var totalVotes = options.Sum(x => x.VoteCount);
        var isClosed = endsAt.HasValue && endsAt.Value <= DateTime.UtcNow;

        return new PostPoll(postId, endsAt, options, totalVotes, userOptionId, isClosed);
    }

    private static async Task<IReadOnlyList<DocumentSummary>> ReadDocumentsAsync(SqlCommand command)
    {
        var documents = new List<DocumentSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            documents.Add(new DocumentSummary(reader.GetInt32(0), reader.GetString(1), reader.GetDateTime(2),
                reader.GetBoolean(3), reader.GetString(4), reader.GetString(5), reader.GetDateTime(6), reader.GetInt32(7), reader.GetBoolean(8)));
        }

        return documents;
    }

    private static async Task<Dictionary<int, IReadOnlyList<DocumentEditorBadge>>> LoadDocumentEditorsAsync(
        SqlConnection connection,
        IReadOnlyList<DocumentSummary> documents)
    {
        var ids = documents.Select(x => x.Id).Distinct().ToList();
        var map = new Dictionary<int, List<DocumentEditorBadge>>();
        if (ids.Count == 0)
        {
            return new Dictionary<int, IReadOnlyList<DocumentEditorBadge>>();
        }

        await using var command = connection.CreateCommand();
        var paramNames = new List<string>(ids.Count);
        for (var i = 0; i < ids.Count; i++)
        {
            var name = $"@docId{i}";
            paramNames.Add(name);
            command.Parameters.AddWithValue(name, ids[i]);
        }

        var inClause = string.Join(", ", paramNames);
        command.CommandText = $"""
SELECT DISTINCT
    src.DocumentId,
    u.Id,
    u.UserName,
    u.DisplayName,
    ISNULL(u.AvatarHue, ABS(CHECKSUM(u.UserName) % 360)) AS AvatarHue,
    CAST(CASE WHEN d.CreatedBy = u.Id THEN 1 ELSE 0 END AS bit) AS IsCreator
FROM (
    SELECT Id AS DocumentId, CreatedBy AS UserId
    FROM Documents
    WHERE Id IN ({inClause})
    UNION
    SELECT DocumentId, UserId
    FROM DocumentPermissions
    WHERE DocumentId IN ({inClause}) AND CanEdit = 1
) src
JOIN Documents d ON d.Id = src.DocumentId
JOIN Users u ON u.Id = src.UserId
WHERE u.IsActive = 1 OR d.CreatedBy = u.Id
ORDER BY src.DocumentId, IsCreator DESC, u.DisplayName, u.UserName
""";

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var docId = reader.GetInt32(0);
            if (!map.TryGetValue(docId, out var list))
            {
                list = [];
                map[docId] = list;
            }

            list.Add(new DocumentEditorBadge(
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4),
                reader.GetBoolean(5)));
        }

        return map.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<DocumentEditorBadge>)pair.Value);
    }
}

public sealed record DocumentEditorBadge(int UserId, string UserName, string DisplayName, int AvatarHue, bool IsCreator);
public sealed record DocumentSummary(
    int Id,
    string Title,
    DateTime UpdatedAt,
    bool CanEdit,
    string Tags,
    string Creator,
    DateTime CreatedAt,
    int CreatedBy,
    bool CanDelete,
    IReadOnlyList<DocumentEditorBadge>? Editors = null);
public sealed record DocumentCollaborator(int Id, string UserName, string DisplayName, bool CanEdit, bool IsAdmin, bool IsCreator = false, int AvatarHue = 204);
public sealed record DocumentCell(int RowNo, int ColNo, string Value);
public sealed record DocumentMentionDraft(int SheetIndex, int Row, int Column, int UserId, string? DisplayName, string? UserName);
public sealed record DocumentMentionSummary(
    int Id,
    int DocumentId,
    int SheetIndex,
    int Row,
    int Column,
    int UserId,
    string UserName,
    string DisplayName,
    int AvatarHue);
public sealed record PostSummary(
    int Id,
    string Title,
    string Body,
    string? ImagePath,
    DateTime CreatedAt,
    string Author,
    int AuthorHue,
    int CommentCount,
    int LikeCount,
    bool LikedByCurrentUser,
    int CreatedBy,
    IReadOnlyList<PostAttachment> Attachments,
    PostPoll? Poll);
public sealed record PostAttachment(int Id, int PostId, string FileName, string StoredPath, string ContentType, long FileSize, string DisplayKind, int SortOrder, string? InlineLanguage = null);
public sealed record PostAttachmentDraft(string FileName, string StoredPath, string ContentType, long FileSize, string DisplayKind, string? InlineLanguage = null);
public sealed record CommentAttachment(int Id, int CommentId, int PostId, string FileName, string StoredPath, string ContentType, long FileSize, string DisplayKind, int SortOrder, string? InlineLanguage = null);
public sealed record CommentAttachmentDraft(string FileName, string StoredPath, string ContentType, long FileSize, string DisplayKind, string? InlineLanguage = null);
public sealed record PostPoll(int PostId, DateTime? EndsAt, IReadOnlyList<PostPollOption> Options, int TotalVotes, int? UserOptionId, bool IsClosed);
public sealed record PostPollOption(int Id, int PostId, string OptionText, int SortOrder, int VoteCount);
public sealed record PostPollDraft(IReadOnlyList<string> Options, DateTime? EndsAt);
public sealed record CommentSummary(int Id, string Body, DateTime CreatedAt, string Author, int AuthorHue, int CreatedBy, int? ParentCommentId, int LikeCount, bool LikedByCurrentUser, int Depth, IReadOnlyList<CommentAttachment> Attachments);
public sealed record MentionUser(int Id, string UserName, string DisplayName, int AvatarHue = 204);
public sealed record NotificationSummary(
    int Id,
    string Kind,
    bool IsRead,
    DateTime CreatedAt,
    int? PostId,
    int? CommentId,
    int? ParentCommentId,
    string Actor,
    string PostTitle,
    string CommentBody,
    int? DocumentId);
