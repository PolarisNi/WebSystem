/*
默认管理员和示例表格初始化脚本

默认管理员：
- 工号：000001
- 姓名：系统管理员

注意：
- PasswordHash 使用程序兼容的 PBKDF2 哈希格式。
- 首次登录后请在登录页“修改密码”中立即修改默认密码。
*/

USE WebSystem;
GO

DECLARE @AdminUserName nvarchar(64) = N'000001';
DECLARE @AdminDisplayName nvarchar(100) = N'系统管理员';
DECLARE @DefaultPasswordHash nvarchar(300) = N'gjYeGRxgxZLBFwmXGXCwSw==.6RXNLPDWeiZNyGfT/WXQhW1Tts/oGGV7sPU9jWOt5Pk=';

IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE UserName = @AdminUserName)
BEGIN
    INSERT INTO dbo.Users(UserName, DisplayName, PasswordHash, Role, CanPost, IsActive, AvatarHue)
    VALUES(@AdminUserName, @AdminDisplayName, @DefaultPasswordHash, N'Admin', 1, 1, ABS(CHECKSUM(NEWID()) % 360));
END
ELSE
BEGIN
    UPDATE dbo.Users
    SET DisplayName = @AdminDisplayName,
        Role = N'Admin',
        CanPost = 1,
        IsActive = 1
    WHERE UserName = @AdminUserName;
END
GO

DECLARE @AdminId int = (SELECT TOP 1 Id FROM dbo.Users WHERE UserName = N'000001');

IF @AdminId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.Documents)
BEGIN
    INSERT INTO dbo.Documents(Title, CreatedBy, Tags)
    VALUES
        (N'研发进度共享表', @AdminId, N'进度,研发'),
        (N'问题点跟踪表', @AdminId, N'问题,现场');

    INSERT INTO dbo.DocumentPermissions(DocumentId, UserId, CanEdit)
    SELECT Id, @AdminId, 1
    FROM dbo.Documents;
END
GO
