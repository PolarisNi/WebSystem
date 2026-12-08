# 知识库

一个面向内网部署的 ASP.NET Core + SQL Server 协同系统，包含共享表格、Excel 导出、帖子/评论、帖子检索、用户权限和表格编辑权限管理。

## 默认账号

首次启动且用户表为空时，会创建工号 `000001` 的系统管理员。口令不写入文档。请在首次登录后立即修改。

## 本机运行

```powershell
dotnet run
```

默认连接字符串在 `appsettings.json`：

```json
"Default": "Server=localhost;Database=WebSystem;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True"
```

首次启动会自动创建 `WebSystem` 数据库、基础表和默认管理员。

## IIS 部署

1. 在工控机安装 .NET 8 Hosting Bundle。
2. 发布站点：

```powershell
dotnet publish -c Release -o C:\WebDeploy\WebSystem
```

3. IIS 新建站点，物理路径指向 `C:\WebDeploy\WebSystem`。
4. 应用程序池设置为“无托管代码”。
5. 确认 SQL Server 允许站点身份访问 `WebSystem` 数据库，或把连接字符串改为 SQL 账号密码。

## 功能说明

- 共享表格：40 行 x 12 列，支持多用户实时同步，按用户控制编辑权限。
- Excel 导出：导出为 Excel 可打开的 `.xls` XML 格式，不依赖第三方 Excel 包。
- 帖子：支持标题、正文、图片上传、回复评论和全文检索。
- 权限：管理员可创建用户、停用用户、设置管理员角色、设置发帖权限和表格编辑权限。

## 后续可扩展点

- 增加更多共享表格的创建/删除入口。
- 增加密码修改页面。
- 将帖子检索升级为 SQL Server Full-Text Search。
- 增加附件、@提醒、操作审计和部门分组权限。
