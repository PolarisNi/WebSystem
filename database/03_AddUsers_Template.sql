/*
批量添加账号模板

字段说明：
- UserName：工号，登录时输入。
- DisplayName：姓名，页面展示用。
- Role：Admin 或 User。Admin 可见权限管理入口，可授权其他管理员，可管理论坛和表格权限。
- CanPost：是否允许发布论坛动态，1=允许，0=禁止。
- IsActive：账号是否启用，1=启用，0=停用。
- PasswordHash：使用与程序相同的 PBKDF2 哈希。用户首次登录后请立即修改口令。
*/

USE WebSystem;
GO

DECLARE @DefaultPasswordHash nvarchar(300) = N'gjYeGRxgxZLBFwmXGXCwSw==.6RXNLPDWeiZNyGfT/WXQhW1Tts/oGGV7sPU9jWOt5Pk=';

/* 示例：复制下面 INSERT 行，改成现场工号和姓名后执行。 */
INSERT INTO dbo.Users(UserName, DisplayName, PasswordHash, Role, CanPost, IsActive, AvatarHue)
VALUES
    (N'000002', N'张三', @DefaultPasswordHash, N'User', 1, 1, ABS(CHECKSUM(NEWID()) % 360)),
    (N'000003', N'李四', @DefaultPasswordHash, N'User', 1, 1, ABS(CHECKSUM(NEWID()) % 360));

/*
授权某个用户为管理员：
UPDATE dbo.Users SET Role = N'Admin' WHERE UserName = N'000002';

停用某个用户：
UPDATE dbo.Users SET IsActive = 0 WHERE UserName = N'000003';

禁止某个用户发帖：
UPDATE dbo.Users SET CanPost = 0 WHERE UserName = N'000003';
*/
