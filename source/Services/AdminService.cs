using Microsoft.Data.SqlClient;
using WebSystem.Data;

namespace WebSystem.Services;

/// <summary>
/// 后台权限与公告管理服务，处理账号维护、表格授权及公告附件管理
/// </summary>
public sealed class AdminService(AppDb db, PasswordHasher passwordHasher)
{
    public async Task<IReadOnlyList<UserAdminRow>> GetUsersAsync()
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, UserName, DisplayName, Role, CanPost, IsActive, CreatedAt, ISNULL(AvatarHue, 204) FROM Users ORDER BY Id";
        var users = new List<UserAdminRow>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            users.Add(new UserAdminRow(reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetBoolean(4), reader.GetBoolean(5), reader.GetDateTime(6),
                reader.GetInt32(7)));
        }

        return users;
    }

    public async Task<CreateUserResult> CreateUserAsync(
        string userName,
        string displayName,
        string password,
        string role,
        bool canPost,
        bool isActive = true)
    {
        var normalizedUserName = userName.Trim();
        var normalizedDisplayName = displayName.Trim();

        await using var connection = db.OpenConnection();
        await using var checkCommand = connection.CreateCommand();
        checkCommand.CommandText = "SELECT 1 FROM Users WHERE UserName = @UserName";
        checkCommand.Parameters.AddWithValue("@UserName", normalizedUserName);
        if (await checkCommand.ExecuteScalarAsync() is not null)
        {
            return new CreateUserResult(false, null, "创建失败：该工号已存在，请更换工号。");
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """
INSERT INTO Users(UserName, DisplayName, PasswordHash, Role, CanPost, IsActive, AvatarHue)
OUTPUT INSERTED.Id
VALUES(@UserName, @DisplayName, @PasswordHash, @Role, @CanPost, @IsActive, @AvatarHue)
""";
        command.Parameters.AddWithValue("@UserName", normalizedUserName);
        command.Parameters.AddWithValue("@DisplayName", normalizedDisplayName);
        command.Parameters.AddWithValue("@PasswordHash", passwordHasher.Hash(password));
        command.Parameters.AddWithValue("@Role", role == "Admin" ? "Admin" : "User");
        command.Parameters.AddWithValue("@CanPost", canPost);
        command.Parameters.AddWithValue("@IsActive", isActive);
        command.Parameters.AddWithValue("@AvatarHue", Random.Shared.Next(0, 360));

        try
        {
            var newId = Convert.ToInt32(await command.ExecuteScalarAsync());
            return new CreateUserResult(true, newId, null);
        }
        catch (SqlException ex) when (ex.Number is 2627 or 2601)
        {
            return new CreateUserResult(false, null, "创建失败：该工号已存在，请更换工号。");
        }
    }

    public async Task UpdateUserAsync(int id, string displayName, string role, bool canPost, bool isActive)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Users SET DisplayName=@DisplayName, Role=@Role, CanPost=@CanPost, IsActive=@IsActive WHERE Id=@Id";
        command.Parameters.AddWithValue("@Id", id);
        command.Parameters.AddWithValue("@DisplayName", displayName.Trim());
        command.Parameters.AddWithValue("@Role", role == "Admin" ? "Admin" : "User");
        command.Parameters.AddWithValue("@CanPost", canPost);
        command.Parameters.AddWithValue("@IsActive", isActive);
        await command.ExecuteNonQueryAsync();
    }

    public async Task SetDocumentPermissionAsync(int documentId, int userId, bool canEdit)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
MERGE DocumentPermissions AS target
USING (SELECT @DocumentId AS DocumentId, @UserId AS UserId) AS source
ON target.DocumentId = source.DocumentId AND target.UserId = source.UserId
WHEN MATCHED THEN UPDATE SET CanEdit = @CanEdit
WHEN NOT MATCHED THEN INSERT(DocumentId, UserId, CanEdit) VALUES(@DocumentId, @UserId, @CanEdit);
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@CanEdit", canEdit);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<DocumentPermissionState?> GetDocumentPermissionAsync(int documentId, int userId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT u.Role,
       CAST(CASE WHEN u.Role = N'Admin' THEN 1 ELSE ISNULL(p.CanEdit, 0) END AS bit) AS EffectiveCanEdit,
       ISNULL(p.CanEdit, 0) AS StoredCanEdit
FROM Users u
LEFT JOIN DocumentPermissions p ON p.UserId = u.Id AND p.DocumentId = @DocumentId
WHERE u.Id = @UserId AND EXISTS(SELECT 1 FROM Documents WHERE Id = @DocumentId)
""";
        command.Parameters.AddWithValue("@DocumentId", documentId);
        command.Parameters.AddWithValue("@UserId", userId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        var isAdmin = reader.GetString(0) == "Admin";
        return new DocumentPermissionState(
            documentId,
            userId,
            reader.GetBoolean(1),
            reader.GetBoolean(2),
            isAdmin);
    }

    public async Task<IReadOnlyList<AnnouncementSummary>> GetAnnouncementsAsync()
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT a.Id, a.Title, a.Body, a.CreatedAt, a.UpdatedAt, u.DisplayName
FROM Announcements a
JOIN Users u ON u.Id = a.CreatedBy
ORDER BY a.UpdatedAt DESC, a.Id DESC
""";

        var announcements = (await ReadAnnouncementsAsync(command)).ToList();
        for (var index = 0; index < announcements.Count; index++)
        {
            announcements[index] = announcements[index] with
            {
                Attachments = await GetAnnouncementAttachmentsAsync(connection, announcements[index].Id)
            };
        }

        return announcements;
    }

    public async Task<int> CreateAnnouncementAsync(
        string title,
        string body,
        CurrentUser user,
        IReadOnlyList<AnnouncementAttachmentDraft>? attachments = null)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        command.CommandText = """
INSERT INTO Announcements(Title, Body, CreatedBy)
OUTPUT INSERTED.Id
VALUES(@Title, @Body, @UserId)
""";
        command.Parameters.AddWithValue("@Title", title.Trim());
        command.Parameters.AddWithValue("@Body", body.Trim());
        command.Parameters.AddWithValue("@UserId", user.Id);
        var announcementId = Convert.ToInt32(await command.ExecuteScalarAsync());

        await AddAnnouncementAttachmentsAsync(command, announcementId, attachments ?? []);
        await transaction.CommitAsync();
        return announcementId;
    }

    public async Task<bool> UpdateAnnouncementAsync(
        int id,
        string title,
        string body,
        IReadOnlyList<AnnouncementAttachmentDraft>? attachments = null)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        command.CommandText = """
UPDATE Announcements
SET Title = @Title,
    Body = @Body,
    UpdatedAt = SYSUTCDATETIME()
WHERE Id = @Id
""";
        command.Parameters.AddWithValue("@Id", id);
        command.Parameters.AddWithValue("@Title", title.Trim());
        command.Parameters.AddWithValue("@Body", body.Trim());
        if (await command.ExecuteNonQueryAsync() == 0)
        {
            await transaction.RollbackAsync();
            return false;
        }

        command.Parameters.Clear();
        command.CommandText = "SELECT ISNULL(MAX(SortOrder), -1) + 1 FROM AnnouncementAttachments WHERE AnnouncementId = @AnnouncementId";
        command.Parameters.AddWithValue("@AnnouncementId", id);
        var startSortOrder = Convert.ToInt32(await command.ExecuteScalarAsync());
        await AddAnnouncementAttachmentsAsync(command, id, attachments ?? [], startSortOrder);
        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> DeleteAnnouncementAsync(int id)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        command.CommandText = """
DELETE FROM AnnouncementAttachments WHERE AnnouncementId = @Id;
DELETE FROM Announcements WHERE Id = @Id;
SELECT @@ROWCOUNT;
""";
        command.Parameters.AddWithValue("@Id", id);
        var deleted = Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
        await transaction.CommitAsync();
        return deleted;
    }

    public async Task<bool> DeleteAnnouncementAttachmentAsync(int attachmentId)
    {
        await using var connection = db.OpenConnection();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction)transaction;
        command.CommandText = "SELECT AnnouncementId FROM AnnouncementAttachments WHERE Id = @AttachmentId";
        command.Parameters.AddWithValue("@AttachmentId", attachmentId);
        var announcementIdValue = await command.ExecuteScalarAsync();
        if (announcementIdValue is null)
        {
            await transaction.RollbackAsync();
            return false;
        }

        var announcementId = Convert.ToInt32(announcementIdValue);
        command.CommandText = "DELETE FROM AnnouncementAttachments WHERE Id = @AttachmentId";
        if (await command.ExecuteNonQueryAsync() == 0)
        {
            await transaction.RollbackAsync();
            return false;
        }

        command.Parameters.Clear();
        command.CommandText = "UPDATE Announcements SET UpdatedAt = SYSUTCDATETIME() WHERE Id = @AnnouncementId";
        command.Parameters.AddWithValue("@AnnouncementId", announcementId);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task<AnnouncementAttachment?> GetAnnouncementAttachmentAsync(int attachmentId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, AnnouncementId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder
FROM AnnouncementAttachments
WHERE Id = @AttachmentId
""";
        command.Parameters.AddWithValue("@AttachmentId", attachmentId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return ReadAnnouncementAttachment(reader);
    }

    public async Task<IReadOnlyList<AnnouncementAttachment>> GetAnnouncementImageAttachmentsAsync(int announcementId)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
SELECT Id, AnnouncementId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder
FROM AnnouncementAttachments
WHERE AnnouncementId = @AnnouncementId AND DisplayKind = N'image'
ORDER BY SortOrder, Id
""";
        command.Parameters.AddWithValue("@AnnouncementId", announcementId);
        return await ReadAnnouncementAttachmentsAsync(command);
    }

    private static async Task AddAnnouncementAttachmentsAsync(
        SqlCommand command,
        int announcementId,
        IReadOnlyList<AnnouncementAttachmentDraft> attachments,
        int startSortOrder = 0)
    {
        for (var index = 0; index < attachments.Count; index++)
        {
            var attachment = attachments[index];
            command.Parameters.Clear();
            command.CommandText = """
INSERT INTO AnnouncementAttachments(AnnouncementId, FileName, StoredPath, ContentType, FileSize, DisplayKind, SortOrder)
VALUES(@AnnouncementId, @FileName, @StoredPath, @ContentType, @FileSize, @DisplayKind, @SortOrder)
""";
            command.Parameters.AddWithValue("@AnnouncementId", announcementId);
            command.Parameters.AddWithValue("@FileName", attachment.FileName);
            command.Parameters.AddWithValue("@StoredPath", attachment.StoredPath);
            command.Parameters.AddWithValue("@ContentType", attachment.ContentType);
            command.Parameters.AddWithValue("@FileSize", attachment.FileSize);
            command.Parameters.AddWithValue("@DisplayKind", attachment.DisplayKind);
            command.Parameters.AddWithValue("@SortOrder", startSortOrder + index);
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<IReadOnlyList<AnnouncementSummary>> ReadAnnouncementsAsync(SqlCommand command)
    {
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

        return announcements;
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
        return await ReadAnnouncementAttachmentsAsync(command);
    }

    private static async Task<IReadOnlyList<AnnouncementAttachment>> ReadAnnouncementAttachmentsAsync(SqlCommand command)
    {
        var attachments = new List<AnnouncementAttachment>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            attachments.Add(ReadAnnouncementAttachment(reader));
        }

        return attachments;
    }

    private static AnnouncementAttachment ReadAnnouncementAttachment(SqlDataReader reader)
        => new(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5),
            reader.GetString(6),
            reader.GetInt32(7));
}

public sealed record UserAdminRow(int Id, string UserName, string DisplayName, string Role, bool CanPost, bool IsActive, DateTime CreatedAt, int AvatarHue = 204);
public sealed record CreateUserResult(bool Success, int? UserId, string? ErrorMessage);
public sealed record DocumentPermissionState(int DocumentId, int UserId, bool CanEdit, bool StoredCanEdit, bool IsAdmin);
public sealed record AnnouncementSummary(
    int Id,
    string Title,
    string Body,
    string Author,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<AnnouncementAttachment> Attachments);
public sealed record AnnouncementAttachment(int Id, int AnnouncementId, string FileName, string StoredPath, string ContentType, long FileSize, string DisplayKind, int SortOrder);
public sealed record AnnouncementAttachmentDraft(string FileName, string StoredPath, string ContentType, long FileSize, string DisplayKind);
