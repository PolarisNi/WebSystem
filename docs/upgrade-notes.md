# 升级说明

本版在现有 ASP.NET Core 8 站点上增加知识答题，不替换数据库，也不清空上传目录。

## 知识答题

新增表只在不存在时创建，不改论坛、通知、表格和权限的现有表：

- `QuizModules`：三个固定模块（视觉算法、编程语言、硬件知识）。已有模块的出题方式、题量和时长不会在启动时被覆盖。新装时默认未开放、全部出完、10 题、30 分钟，避免空题库直接开考。
- `QuizQuestions`、`QuizOptions`：题库和选项。题目编号有值时唯一。未出现在本次导入文件里的旧题不会删除。
- `QuizSubmissions`：普通用户交题。待审核、已通过、已驳回。
- `QuizAttempts`、`QuizAttemptItems`：正式答题和再练。再练 `IsPractice = 1`，不计入排名。
- `QuizWrongItems`：只记录当前用户在正式答题中答错的题。正式答题答对后删除；再练答对不删除。

升级时任选其一，都会保留已有 SQL Server 数据和 `wwwroot/uploads`：

1. 由数据库管理员执行 `database/04_AddQuiz.sql`。同一份脚本也在 `source/deployment/04_AddQuiz.sql`。只执行旧的 `01_CreateDatabaseAndTables.sql` 不会建出这些表。
2. 直接启动应用。`DbInitializer` 会执行嵌入的同一份幂等脚本。

知识答题的页面脚本都在站点内：`wwwroot/lib/gsap/gsap.min.js`、`wwwroot/lib/countup/countUp.umd.js`、`wwwroot/js/quiz.js`。页面不访问 CDN。题目配图写到 `wwwroot/uploads/quiz/`，不覆盖其他上传文件。

本文不记录口令或连接串。

## 上一版论坛与编辑器

本版在现有 ASP.NET Core 8 站点上更新，不替换数据库，也不清空上传目录。

## 保留的数据

- 保留 SQL Server 中现有业务库。升级脚本和启动初始化都只在表或列不存在时创建。
- 保留站点 `wwwroot/uploads`，以及现场如果已经使用的 `App_Data`。
- 不覆盖已有用户、帖子、评论、表格、权限和通知。

## 操作

1. 备份数据库和 `wwwroot/uploads`。
2. 用新版本程序文件替换站点程序。不要删除上传目录。
3. 任选其一：
   - 重新执行 `database/01_CreateDatabaseAndTables.sql`；
   - 直接启动应用，让 `DbInitializer` 执行同一组幂等语句。
4. 确认新增的可空列 `PostAttachments.InlineLanguage` 和 `CommentAttachments.InlineLanguage` 已存在。旧附件这两列为空，仍按原来的图片或文件展示。

## 本版行为

- 不包含 OnlyOffice，也不需要为它准备服务或配置。
- 在线表格沿用 Luckysheet、`/hubs/documents` 和 `/ws/documents/{id}`。权限规则见 `README_OfflineDeploy.md`。
- 论坛不再单独提供源码上传。帖子和评论的普通附件里，常见源码扩展名、不超过 1 MB、且内容是无 NUL 的 UTF-8 文本时，按代码块展示。语言按扩展名自动识别，预览里只显示语言名称。其他文件仍只提供下载。
- 点击「插入代码块」后，正文下方出现 CodeMirror 编辑器，只编辑这一段代码，带行号和当前语言，输入和粘贴即时高亮。语言用发帖区里的自定义菜单选择，切换后高亮立即更新。点「回到正文」把这段代码写回正文，正文和代码块可以同时保留。
- 上传预览和代码编辑器都限制在发帖、回复卡片宽度内。超长代码行只在代码块内部横向滚动，文件名过长时省略，顶部按钮留在卡片内。
- 代码块超过 30 行时默认只显示前 30 行，可以展开或收起。复制始终是全文。内网 HTTP 没有安全上下文时，复制会退回隐藏文本框和 `document.execCommand("copy")`。
- 语法高亮使用随站点打包的 highlight.js 11.11.1（`wwwroot/lib/highlight.js`）。代码编辑使用随站点打包的 CodeMirror 5.65.18（`wwwroot/lib/codemirror`）。页面不访问 CDN 或外网，也不执行代码。
- 发帖和评论都继续检查 `CanPost`，并复用现有分块上传。

这次编辑器、合并上传和 HTTP 复制不新增数据库列。已有 SQL Server 数据和 `wwwroot/uploads` 保持不变，按上面的步骤替换程序即可。

连接字符串仍使用现场自己的配置。本文不记录口令或带口令的连接串。
