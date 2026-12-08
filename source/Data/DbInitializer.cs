namespace WebSystem.Data;

/// <summary>
/// 数据库初始化器，负责建库、执行建表脚本及写入默认种子账号
/// </summary>
public sealed class DbInitializer(AppDb db)
{
    public async Task InitializeAsync()
    {
        await using var connection = db.OpenMasterConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
IF DB_ID(N'WebSystem') IS NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'CREATE DATABASE WebSystem';
    EXEC(@sql);
END
""";
        await command.ExecuteNonQueryAsync();

        connection.ChangeDatabase("WebSystem");
        command.CommandText = SchemaSql;
        await command.ExecuteNonQueryAsync();
        command.CommandText = QuizSchema.Sql;
        await command.ExecuteNonQueryAsync();
        command.CommandText = ChatSchema.Sql;
        await command.ExecuteNonQueryAsync();

        command.CommandText = "SELECT COUNT(1) FROM Users";
        var count = Convert.ToInt32(await command.ExecuteScalarAsync());
        if (count > 0)
        {
            return;
        }

        command.CommandText = """
INSERT INTO Users(UserName, DisplayName, PasswordHash, Role, CanPost, IsActive)
VALUES(N'000001', N'系统管理员', @PasswordHash, N'Admin', 1, 1);

INSERT INTO Documents(Title, CreatedBy, Tags)
VALUES(N'研发进度共享表', 1, N'进度,研发'), (N'问题点跟踪表', 1, N'问题,现场');

INSERT INTO DocumentPermissions(DocumentId, UserId, CanEdit)
SELECT Id, 1, 1 FROM Documents;
""";
        command.Parameters.Clear();
        command.Parameters.AddWithValue("@PasswordHash", InitialAdminPasswordHash);
        await command.ExecuteNonQueryAsync();
    }

    private const string InitialAdminPasswordHash = "gjYeGRxgxZLBFwmXGXCwSw==.6RXNLPDWeiZNyGfT/WXQhW1Tts/oGGV7sPU9jWOt5Pk=";

    private const string SchemaSql = """
IF OBJECT_ID(N'Users') IS NULL
BEGIN
    CREATE TABLE Users(
        Id int IDENTITY(1,1) PRIMARY KEY,
        UserName nvarchar(64) NOT NULL UNIQUE,
        DisplayName nvarchar(100) NOT NULL,
        PasswordHash nvarchar(300) NOT NULL,
        Role nvarchar(20) NOT NULL DEFAULT N'User',
        CanPost bit NOT NULL DEFAULT 1,
        IsActive bit NOT NULL DEFAULT 1,
        AvatarHue int NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
ELSE
BEGIN
    IF COL_LENGTH('Users', 'AvatarHue') IS NULL
        ALTER TABLE Users ADD AvatarHue int NULL;
END

EXEC(N'UPDATE Users SET AvatarHue = ABS(CHECKSUM(NEWID()) % 360) WHERE AvatarHue IS NULL;');

IF OBJECT_ID(N'Documents') IS NULL
BEGIN
    CREATE TABLE Documents(
        Id int IDENTITY(1,1) PRIMARY KEY,
        Title nvarchar(160) NOT NULL,
        Tags nvarchar(240) NOT NULL DEFAULT N'',
        CreatedBy int NOT NULL,
        ContentJson nvarchar(max) NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
ELSE
BEGIN
    IF COL_LENGTH('Documents', 'Tags') IS NULL
        ALTER TABLE Documents ADD Tags nvarchar(240) NOT NULL CONSTRAINT DF_Documents_Tags DEFAULT N'';
    IF COL_LENGTH('Documents', 'CreatedAt') IS NULL
        ALTER TABLE Documents ADD CreatedAt datetime2 NOT NULL CONSTRAINT DF_Documents_CreatedAt DEFAULT SYSUTCDATETIME();
    IF COL_LENGTH('Documents', 'ContentJson') IS NULL
        ALTER TABLE Documents ADD ContentJson nvarchar(max) NULL;
END

IF OBJECT_ID(N'DocumentPermissions') IS NULL
BEGIN
    CREATE TABLE DocumentPermissions(
        DocumentId int NOT NULL,
        UserId int NOT NULL,
        CanEdit bit NOT NULL DEFAULT 0,
        CONSTRAINT PK_DocumentPermissions PRIMARY KEY(DocumentId, UserId)
    );
END

IF OBJECT_ID(N'DocumentCells') IS NULL
BEGIN
    CREATE TABLE DocumentCells(
        DocumentId int NOT NULL,
        RowNo int NOT NULL,
        ColNo int NOT NULL,
        Value nvarchar(max) NOT NULL DEFAULT N'',
        UpdatedBy int NOT NULL,
        UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_DocumentCells PRIMARY KEY(DocumentId, RowNo, ColNo)
    );
END

IF OBJECT_ID(N'DocumentMentions') IS NULL
BEGIN
    CREATE TABLE DocumentMentions(
        Id int IDENTITY(1,1) PRIMARY KEY,
        DocumentId int NOT NULL,
        SheetIndex int NOT NULL DEFAULT 0,
        RowNo int NOT NULL,
        ColNo int NOT NULL,
        MentionedUserId int NOT NULL,
        MentionedBy int NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_DocumentMentions_DocumentCell ON DocumentMentions(DocumentId, SheetIndex, RowNo, ColNo);
    CREATE INDEX IX_DocumentMentions_User ON DocumentMentions(MentionedUserId, CreatedAt DESC);
END

IF OBJECT_ID(N'Posts') IS NULL
BEGIN
    CREATE TABLE Posts(
        Id int IDENTITY(1,1) PRIMARY KEY,
        Title nvarchar(180) NOT NULL,
        Body nvarchar(max) NOT NULL,
        ImagePath nvarchar(260) NULL,
        CreatedBy int NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_Posts_Search ON Posts(Title, CreatedAt DESC);
END

IF OBJECT_ID(N'Comments') IS NULL
BEGIN
    CREATE TABLE Comments(
        Id int IDENTITY(1,1) PRIMARY KEY,
        PostId int NOT NULL,
        ParentCommentId int NULL,
        Body nvarchar(max) NOT NULL,
        CreatedBy int NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
ELSE
BEGIN
    IF COL_LENGTH('Comments', 'ParentCommentId') IS NULL
        ALTER TABLE Comments ADD ParentCommentId int NULL;
END

IF OBJECT_ID(N'PostAttachments') IS NULL
BEGIN
    CREATE TABLE PostAttachments(
        Id int IDENTITY(1,1) PRIMARY KEY,
        PostId int NOT NULL,
        FileName nvarchar(260) NOT NULL,
        StoredPath nvarchar(500) NOT NULL,
        ContentType nvarchar(160) NOT NULL DEFAULT N'application/octet-stream',
        FileSize bigint NOT NULL DEFAULT 0,
        DisplayKind nvarchar(24) NOT NULL DEFAULT N'file',
        SortOrder int NOT NULL DEFAULT 0,
        InlineLanguage nvarchar(32) NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_PostAttachments_PostId ON PostAttachments(PostId, SortOrder, Id);
END
ELSE
BEGIN
    IF COL_LENGTH('PostAttachments', 'InlineLanguage') IS NULL
        ALTER TABLE PostAttachments ADD InlineLanguage nvarchar(32) NULL;
END

IF OBJECT_ID(N'CommentAttachments') IS NULL
BEGIN
    CREATE TABLE CommentAttachments(
        Id int IDENTITY(1,1) PRIMARY KEY,
        CommentId int NOT NULL,
        PostId int NOT NULL,
        FileName nvarchar(260) NOT NULL,
        StoredPath nvarchar(500) NOT NULL,
        ContentType nvarchar(160) NOT NULL DEFAULT N'application/octet-stream',
        FileSize bigint NOT NULL DEFAULT 0,
        DisplayKind nvarchar(24) NOT NULL DEFAULT N'file',
        SortOrder int NOT NULL DEFAULT 0,
        InlineLanguage nvarchar(32) NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_CommentAttachments_CommentId ON CommentAttachments(CommentId, SortOrder, Id);
    CREATE INDEX IX_CommentAttachments_PostId ON CommentAttachments(PostId);
END
ELSE
BEGIN
    IF COL_LENGTH('CommentAttachments', 'InlineLanguage') IS NULL
        ALTER TABLE CommentAttachments ADD InlineLanguage nvarchar(32) NULL;
END

IF OBJECT_ID(N'PostPolls') IS NULL
BEGIN
    CREATE TABLE PostPolls(
        PostId int NOT NULL PRIMARY KEY,
        EndsAt datetime2 NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
END

IF OBJECT_ID(N'PostPollOptions') IS NULL
BEGIN
    CREATE TABLE PostPollOptions(
        Id int IDENTITY(1,1) PRIMARY KEY,
        PostId int NOT NULL,
        OptionText nvarchar(80) NOT NULL,
        SortOrder int NOT NULL DEFAULT 0
    );
    CREATE INDEX IX_PostPollOptions_PostId ON PostPollOptions(PostId, SortOrder, Id);
END

IF OBJECT_ID(N'PostPollVotes') IS NULL
BEGIN
    CREATE TABLE PostPollVotes(
        PostId int NOT NULL,
        OptionId int NOT NULL,
        UserId int NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_PostPollVotes PRIMARY KEY(PostId, UserId)
    );
    CREATE INDEX IX_PostPollVotes_OptionId ON PostPollVotes(OptionId);
END

IF OBJECT_ID(N'PostLikes') IS NULL
BEGIN
    CREATE TABLE PostLikes(
        PostId int NOT NULL,
        UserId int NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_PostLikes PRIMARY KEY(PostId, UserId)
    );
    CREATE INDEX IX_PostLikes_UserId ON PostLikes(UserId, CreatedAt DESC);
END

IF OBJECT_ID(N'CommentLikes') IS NULL
BEGIN
    CREATE TABLE CommentLikes(
        CommentId int NOT NULL,
        UserId int NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_CommentLikes PRIMARY KEY(CommentId, UserId)
    );
    CREATE INDEX IX_CommentLikes_UserId ON CommentLikes(UserId, CreatedAt DESC);
END

IF OBJECT_ID(N'Notifications') IS NULL
BEGIN
    CREATE TABLE Notifications(
        Id int IDENTITY(1,1) PRIMARY KEY,
        UserId int NOT NULL,
        ActorId int NOT NULL,
        PostId int NULL,
        CommentId int NULL,
        ParentCommentId int NULL,
        DocumentId int NULL,
        Kind nvarchar(32) NOT NULL,
        IsRead bit NOT NULL DEFAULT 0,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_Notifications_UserRead ON Notifications(UserId, IsRead, CreatedAt DESC);
    CREATE INDEX IX_Notifications_PostId ON Notifications(PostId);
    CREATE INDEX IX_Notifications_CommentId ON Notifications(CommentId);
    CREATE INDEX IX_Notifications_DocumentId ON Notifications(DocumentId);
END
ELSE
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM sys.columns c
        JOIN sys.objects o ON o.object_id = c.object_id
        WHERE o.name = N'Notifications' AND c.name = N'DocumentId'
    )
    BEGIN
        ALTER TABLE Notifications ADD DocumentId int NULL;
        CREATE INDEX IX_Notifications_DocumentId ON Notifications(DocumentId);
    END

    IF EXISTS (
        SELECT 1
        FROM sys.columns c
        JOIN sys.objects o ON o.object_id = c.object_id
        WHERE o.name = N'Notifications' AND c.name = N'PostId' AND c.is_nullable = 0
    )
    BEGIN
        IF OBJECT_ID(N'FK_Notifications_Posts', N'F') IS NOT NULL
            ALTER TABLE Notifications DROP CONSTRAINT FK_Notifications_Posts;
        ALTER TABLE Notifications ALTER COLUMN PostId int NULL;
    END

    IF EXISTS (
        SELECT 1
        FROM sys.columns c
        JOIN sys.objects o ON o.object_id = c.object_id
        WHERE o.name = N'Notifications' AND c.name = N'CommentId' AND c.is_nullable = 0
    )
    BEGIN
        IF OBJECT_ID(N'FK_Notifications_Comments', N'F') IS NOT NULL
            ALTER TABLE Notifications DROP CONSTRAINT FK_Notifications_Comments;
        ALTER TABLE Notifications ALTER COLUMN CommentId int NULL;
    END
END

IF OBJECT_ID(N'Announcements') IS NULL
BEGIN
    CREATE TABLE Announcements(
        Id int IDENTITY(1,1) PRIMARY KEY,
        Title nvarchar(160) NOT NULL,
        Body nvarchar(max) NOT NULL,
        CreatedBy int NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_Announcements_UpdatedAt ON Announcements(UpdatedAt DESC, Id DESC);
END
ELSE
BEGIN
    IF COL_LENGTH('Announcements', 'UpdatedAt') IS NULL
        ALTER TABLE Announcements ADD UpdatedAt datetime2 NOT NULL CONSTRAINT DF_Announcements_UpdatedAt DEFAULT SYSUTCDATETIME();
END

IF OBJECT_ID(N'AnnouncementAttachments') IS NULL
BEGIN
    CREATE TABLE AnnouncementAttachments(
        Id int IDENTITY(1,1) PRIMARY KEY,
        AnnouncementId int NOT NULL,
        FileName nvarchar(260) NOT NULL,
        StoredPath nvarchar(500) NOT NULL,
        ContentType nvarchar(160) NOT NULL DEFAULT N'application/octet-stream',
        FileSize bigint NOT NULL DEFAULT 0,
        DisplayKind nvarchar(24) NOT NULL DEFAULT N'file',
        SortOrder int NOT NULL DEFAULT 0,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    CREATE INDEX IX_AnnouncementAttachments_AnnouncementId ON AnnouncementAttachments(AnnouncementId, SortOrder, Id);
END

IF OBJECT_ID(N'Posts') IS NOT NULL
   AND OBJECT_ID(N'Notifications') IS NOT NULL
   AND OBJECT_ID(N'FK_Notifications_Posts', N'F') IS NULL
BEGIN
    ALTER TABLE Notifications
    ADD CONSTRAINT FK_Notifications_Posts
    FOREIGN KEY(PostId) REFERENCES Posts(Id);
END

IF OBJECT_ID(N'Comments') IS NOT NULL
   AND OBJECT_ID(N'Notifications') IS NOT NULL
   AND OBJECT_ID(N'FK_Notifications_Comments', N'F') IS NULL
BEGIN
    ALTER TABLE Notifications
    ADD CONSTRAINT FK_Notifications_Comments
    FOREIGN KEY(CommentId) REFERENCES Comments(Id);
END

IF OBJECT_ID(N'Documents') IS NOT NULL
   AND OBJECT_ID(N'Notifications') IS NOT NULL
   AND OBJECT_ID(N'FK_Notifications_Documents', N'F') IS NULL
BEGIN
    ALTER TABLE Notifications
    ADD CONSTRAINT FK_Notifications_Documents
    FOREIGN KEY(DocumentId) REFERENCES Documents(Id);
END

IF OBJECT_ID(N'Posts') IS NOT NULL
   AND OBJECT_ID(N'PostLikes') IS NOT NULL
   AND OBJECT_ID(N'FK_PostLikes_Posts', N'F') IS NULL
BEGIN
    ALTER TABLE PostLikes
    ADD CONSTRAINT FK_PostLikes_Posts
    FOREIGN KEY(PostId) REFERENCES Posts(Id);
END

IF OBJECT_ID(N'Users') IS NOT NULL
   AND OBJECT_ID(N'PostLikes') IS NOT NULL
   AND OBJECT_ID(N'FK_PostLikes_Users', N'F') IS NULL
BEGIN
    ALTER TABLE PostLikes
    ADD CONSTRAINT FK_PostLikes_Users
    FOREIGN KEY(UserId) REFERENCES Users(Id);
END

IF OBJECT_ID(N'Comments') IS NOT NULL
   AND OBJECT_ID(N'CommentLikes') IS NOT NULL
   AND OBJECT_ID(N'FK_CommentLikes_Comments', N'F') IS NULL
BEGIN
    ALTER TABLE CommentLikes
    ADD CONSTRAINT FK_CommentLikes_Comments
    FOREIGN KEY(CommentId) REFERENCES Comments(Id);
END

IF OBJECT_ID(N'Users') IS NOT NULL
   AND OBJECT_ID(N'CommentLikes') IS NOT NULL
   AND OBJECT_ID(N'FK_CommentLikes_Users', N'F') IS NULL
BEGIN
    ALTER TABLE CommentLikes
    ADD CONSTRAINT FK_CommentLikes_Users
    FOREIGN KEY(UserId) REFERENCES Users(Id);
END

IF OBJECT_ID(N'Users') IS NOT NULL
   AND OBJECT_ID(N'Announcements') IS NOT NULL
   AND OBJECT_ID(N'FK_Announcements_Users_CreatedBy', N'F') IS NULL
BEGIN
    ALTER TABLE Announcements
    ADD CONSTRAINT FK_Announcements_Users_CreatedBy
    FOREIGN KEY(CreatedBy) REFERENCES Users(Id);
END

IF OBJECT_ID(N'Announcements') IS NOT NULL
   AND OBJECT_ID(N'AnnouncementAttachments') IS NOT NULL
   AND OBJECT_ID(N'FK_AnnouncementAttachments_Announcements', N'F') IS NULL
BEGIN
    ALTER TABLE AnnouncementAttachments
    ADD CONSTRAINT FK_AnnouncementAttachments_Announcements
    FOREIGN KEY(AnnouncementId) REFERENCES Announcements(Id);
END
""";
}
