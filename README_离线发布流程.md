# WebSystem 离线部署说明

本包用于内网工控机或现场服务器离线部署。推荐优先使用 `publish` 目录中的自包含发布版，目标机器不需要联网下载 .NET 运行时或 NuGet 包。

## 包目录

- `publish/`：Windows x64 自包含应用，直接运行 `WebSystem.exe` 即可启动。
- `database/01_CreateDatabaseAndTables.sql`：完整数据库建表与升级脚本。
- `database/04_AddQuiz.sql`：知识答题新增表。旧库升级时执行这一份，或直接启动应用让初始化补齐。不会清空已有数据。
- `tools/Start-WebSystem.ps1`：以前台方式启动系统，便于现场调试。
- `tools/Install-WindowsService.ps1`：注册为 Windows 服务。
- `tools/Uninstall-WindowsService.ps1`：卸载 Windows 服务。
- `source/`：完整源码备份，不参与现场直接运行。

## 运行前准备

1. 目标机器需要已有 SQL Server，并允许当前运行账号连接。
2. 如果 SQL Server 在本机且数据库账号有建库权限，可直接使用默认配置：

   `Server=localhost;Database=WebSystem;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True`

3. 如果 SQL Server 地址、实例名或账号不同，请编辑 `publish/appsettings.json` 中的 `ConnectionStrings:Default`。
4. 内网 HTTP 部署默认关闭 HTTPS 重定向，因此用 `http://服务器IP:5099` 启动时不会出现 HTTPS 端口警告。若现场配置了 HTTPS 证书，再将 `EnableHttpsRedirection` 改为 `true`。

常见配置示例：

```json
{
  "ConnectionStrings": {
    "Default": "Server=localhost;Database=WebSystem;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
  }
}
```

SQL Server Express 示例：

```json
{
  "ConnectionStrings": {
    "Default": "Server=.\\SQLEXPRESS;Database=WebSystem;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
  }
}
```

SQL 用户密码示例：

```json
{
  "ConnectionStrings": {
    "Default": "Server=<server-ip>;Database=WebSystem;User Id=websystem;Password=你的密码;TrustServerCertificate=True;MultipleActiveResultSets=True"
  }
}
```

上传限制配置示例：

```json
{
  "EnableHttpsRedirection": false,
  "UploadLimits": {
    "MaxRequestBodyBytes": 629145600,
    "ChunkSizeBytes": 67108864,
    "MaxImageBytes": 15728640,
    "MaxFileBytes": 10737418240,
    "MaxImagesPerPost": 15,
    "MaxFilesPerPost": 10
  }
}
```

默认限制含义：

- 单张图片最大 `15MB`。
- 单个普通附件最大 `10GB`。
- 单条帖子或回复最多 `9` 张图片、`10` 个普通附件。
- 大文件按 `64MB` 分片上传。
- 单次上传请求总大小最大 `600MB`，该值同时作用于 Kestrel、ASP.NET Core 表单解析和 IIS `requestFiltering`。

## 快速启动

在 PowerShell 中进入 `publish` 目录：

```powershell
cd C:\WebSystem\publish
.\WebSystem.exe --urls http://0.0.0.0:5099
```

浏览器访问：

```text
http://服务器IP:5099
```

默认管理员账号：

```text
工号：000001
口令由现场管理员保管，不写入本文档。首次登录后请立即修改。
```

首次启动时程序会自动创建 `WebSystem` 数据库和所需表。如果现场数据库账号没有建库权限，请由数据库管理员先执行 `database/01_CreateDatabaseAndTables.sql`。

## 注册为 Windows 服务

以管理员身份打开 PowerShell，在包根目录执行：

```powershell
.\tools\Install-WindowsService.ps1 -AppPath "C:\WebSystem\publish" -Url "http://0.0.0.0:5099"
```

启动服务：

```powershell
Start-Service WebSystem
```

查看服务状态：

```powershell
Get-Service WebSystem
```

卸载服务：

```powershell
.\tools\Uninstall-WindowsService.ps1
```

## IIS 部署说明

如果现场必须使用 IIS，有两种方式：

1. 推荐方式：用本包的 Windows 服务或前台进程运行在 `5099` 端口，IIS 做反向代理。
2. 传统 IIS 托管 ASP.NET Core：目标机器需要已安装 ASP.NET Core Hosting Bundle。若内网不能下载，请提前将微软官方 Hosting Bundle 安装包拷贝到现场机器安装。

由于本包已提供自包含 `WebSystem.exe`，不依赖目标机器安装 .NET Runtime。

如果使用 IIS 托管，包内 `web.config` 已将 `maxAllowedContentLength` 设置为 `629145600` 字节。如果现场继续调大 `UploadLimits:MaxRequestBodyBytes`，也要同步调大 `web.config` 中的 `requestLimits maxAllowedContentLength`。

## 文件上传目录权限

系统上传的帖子图片、评论图片、附件会保存在：

```text
publish\wwwroot\uploads
```

分片上传的大文件临时任务会保存在：

```text
publish\App_Data\upload-sessions
```

如果用 Windows 服务运行，请确保服务账号对 `publish\wwwroot\uploads` 和 `publish\App_Data\upload-sessions` 都有读写权限。

上传大文件时还要确保：

- `publish` 所在磁盘有足够剩余空间。
- 运行账号对 `publish\wwwroot\uploads` 有写入权限。
- 单个普通附件默认最大 `10GB`，浏览器会按 `64MB` 分片上传；`600MB` 是单次请求上限，不是单个文件上限。
- 分片会直接写入临时目标文件，发布成功后再移动到正式附件目录，请至少预留大于待上传文件大小的磁盘空间。

## 防火墙

如果其他内网电脑无法访问，请在服务器上放行端口：

```powershell
New-NetFirewallRule -DisplayName "WebSystem 5099" -Direction Inbound -Protocol TCP -LocalPort 5099 -Action Allow
```

## 数据库表

主要表包括：

- `Users`：登录账号、姓名、权限、密码哈希。
- `Documents`、`DocumentCells`、`DocumentPermissions`：在线表格、表格内容、邀请编辑权限。
- `Posts`、`PostAttachments`、`Comments`、`CommentAttachments`：论坛、帖子附件、回复附件。
- `PostPolls`、`PostPollOptions`、`PostPollVotes`：投票。
- `Notifications`：通知提醒与未读状态，支持帖子评论、评论回复、@ 提及、表格邀请。

完整建表语句以 `database/01_CreateDatabaseAndTables.sql` 为准。

## 表格邀请权限

在线表格默认规则：

- 管理员可编辑全部已存在的表格，也可邀请或撤销其他用户的编辑权限。
- 表格创建者可编辑并删除自己创建的表格，也可邀请或撤销其他用户的编辑权限。
- 被邀请用户会写入 `DocumentPermissions` 且 `CanEdit = 1`，拥有该表格编辑权限。取消勾选后同一行改为 `CanEdit = 0`，不再写入新通知。
- 管理员和创建者的编辑权限不能通过邀请面板撤销。
- 其他用户可以浏览表格，但保存、改单元格和改标题接口会拒绝写入。
- 新邀请会写入 `Notifications`，被邀请用户登录后会在通知页看到提醒。
- 本版本不包含 OnlyOffice。在线表格继续使用现有 Luckysheet 页面。

## 通知清理

通知页支持：

- 打开通知页后自动清除未读角标。
- 每条通知右侧可单独删除。
- 顶部“全部删除”只删除当前登录用户自己的通知。

## 现有数据库升级

如果现场已经部署过旧版本，可以直接重新执行 `database/01_CreateDatabaseAndTables.sql`。该脚本是幂等脚本，会自动补齐本版本新增字段：

- `Notifications.PostId` 允许为空，用于非帖子类通知。
- `Notifications.DocumentId` 用于表格邀请通知。
- `Notifications.CommentId` 允许为空，用于帖子 @ 提及和表格邀请。
- `PostAttachments.InlineLanguage`、`CommentAttachments.InlineLanguage` 用于源码内联时记录下拉选择的语言。

也可以只重新启动应用。启动时 `DbInitializer` 会执行与上述脚本一致的幂等补列，不会清空已有用户、帖子、表格或上传文件。

知识答题的表不在 `01` 脚本里。升级时再执行 `database/04_AddQuiz.sql`，或直接启动应用。启动初始化会跑同一份幂等语句，只在表不存在时创建，并只在三个模块还没有记录时写入默认模块。已有题目、作答、错题和上传文件都保留。说明见 `docs/upgrade-notes.md`。

升级时保留：

- SQL Server 里的现有业务库和全部数据。不要删除数据库，不要重新执行带清空语句的脚本。
- 站点目录下的 `App_Data`（如果现场使用）和 `wwwroot/uploads`。新版本只追加附件，不覆盖已有上传内容。

执行脚本前建议先备份数据库。论坛代码块和源码内联说明见 `docs/upgrade-notes.md`。表格缺陷复核见 `docs/spreadsheet-review.md`。

## SQL Server 兼容性说明

`@` 提及通知和在线表格邀请已改为程序端参数化逐条写入，不依赖 `STRING_SPLIT` 等较新 SQL Server 函数。若现场使用 SQL Server 2014、SQL Server 2016 低兼容级别，或旧内网实例，也不会因为拆分用户 ID 导致发帖/邀请进入错误页。
