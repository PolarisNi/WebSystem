# WebSystem 文档中心与 ONLYOFFICE Docs 集成设计

日期：2026-07-29

## 1. 背景与决策

现有 WebSystem 使用 Luckysheet 实现在线表格，并通过自建的完整工作簿 JSON 保存、SignalR 通知和表格权限表提供协作能力。该实现只覆盖表格，不覆盖 Word 和 PowerPoint，且完整工作簿覆盖保存存在并发冲突风险。

本次改造将完全移除现有在线表格功能，不迁移或保留现有表格记录。新的办公能力采用以下架构：

- WebSystem 继续作为统一业务平台，负责账号、权限、文件、版本、通知和审计。
- ONLYOFFICE Docs Community Edition 作为独立的内网文档编辑服务。
- Word、Excel、PowerPoint 编辑器通过 ONLYOFFICE JavaScript API 嵌入 WebSystem。
- ONLYOFFICE 不直接持有业务主数据；Office 文件及其版本由 WebSystem 管理。
- 预计同时在线编辑用户不超过 20 人。

不采用独立 DocSpace 作为主入口，原因是它会与 WebSystem 重复建设账号、权限、文件入口和管理后台，增加长期维护成本。

## 2. 目标

### 2.1 功能目标

- 完全移除 Luckysheet 在线表格及其数据结构。
- 提供统一的“文档中心”。
- 支持新建、上传、查看、编辑、重命名、搜索、删除 Word、Excel、PowerPoint 文件。
- 支持 DOCX、XLSX、PPTX 的在线多人协同编辑。
- 支持原格式下载和 PDF 导出。
- 支持文件级所有者、编辑者和只读者权限。
- 支持历史版本、版本下载和版本恢复。
- 支持协作者邀请及站内通知。
- ONLYOFFICE 不可用时不影响论坛、通知、账号和管理功能，并允许用户下载原文件。

### 2.2 工程目标

- ONLYOFFICE 与 WebSystem 独立部署、独立升级、独立故障隔离。
- WebSystem 不修改 ONLYOFFICE 源码，只通过公开 API 集成。
- 所有编辑配置和回调使用 JWT 校验。
- 文件写入采用临时文件加原子替换，避免保存中断导致原文件损坏。
- 数据库保存元数据，不保存 Office 二进制正文。
- 保持现有 Razor Pages、SQL Server、Cookie 登录和服务层编码风格。

## 3. 非目标

第一阶段不包含：

- 匿名用户或公网分享链接。
- 跨组织、跨实例联合编辑。
- 移动端专用编辑体验。
- 去除 ONLYOFFICE Community Edition 品牌。
- Office 宏的在线执行。
- 旧表格数据迁移。
- 与 Active Directory、LDAP 或第三方 SSO 集成。
- 全文检索 Office 文件正文。

## 4. 总体架构

```mermaid
flowchart LR
    User["内网浏览器"]
    Web["WebSystem<br/>账号、权限、文件、通知"]
    OO["ONLYOFFICE Docs<br/>在线编辑与协同"]
    SQL["SQL Server<br/>元数据、权限、版本"]
    Disk["文件存储<br/>当前版本与历史版本"]

    User --> Web
    Web --> SQL
    Web --> Disk
    User -->|"加载嵌入式编辑器"| OO
    OO -->|"带令牌下载源文件"| Web
    OO -->|"带令牌保存回调"| Web
    Web -->|"下载编辑结果"| OO
    Web --> Disk
```

### 4.1 WebSystem 职责

- 展示文档列表和编辑器容器页面。
- 判断用户的查看、编辑和管理权限。
- 生成 ONLYOFFICE 编辑器配置及 JWT。
- 提供给 ONLYOFFICE 使用的限时文件下载地址。
- 接收并校验 ONLYOFFICE 保存回调。
- 下载编辑后的文件并创建历史版本。
- 提供原文件下载、版本下载、版本恢复和 PDF 导出入口。
- 记录通知、操作日志和保存错误。

### 4.2 ONLYOFFICE Docs 职责

- 渲染 DOCX、XLSX、PPTX。
- 提供多人实时协同、评论、修订和编辑状态。
- 组装编辑结果。
- 在会话结束或强制保存时调用 WebSystem 回调。
- 提供格式转换服务，包括 PDF 输出。

### 4.3 文件存储职责

建议在发布目录外配置独立存储根目录，避免应用升级覆盖文件：

```text
D:\WebSystemData\office\
  current\
    {documentId}\current.docx
  versions\
    {documentId}\000001.docx
    {documentId}\000002.docx
  exports\
    {documentId}\{version}.pdf
  trash\
    {documentId}\...
  temp\
    callbacks\
    conversions\
```

存储根目录通过配置项指定，程序不得把绝对物理路径返回给浏览器或 ONLYOFFICE。

## 5. 文档中心功能

### 5.1 列表页

导航中的“表格”改为“文档中心”。列表页提供：

- 新建 Word、Excel、PowerPoint。
- 上传 DOCX、XLSX、PPTX。
- 按文件名、类型、创建者、更新时间搜索。
- 展示文件类型、所有者、更新时间、当前权限和最后编辑者。
- 进入编辑、只读预览、下载、权限管理、版本历史和删除操作。

列表仅返回当前用户有权查看的文档；管理员可以查看全部文档。

### 5.2 新建文档

新建时从部署包内的最小合法模板复制文件：

- `blank.docx`
- `blank.xlsx`
- `blank.pptx`

模板作为受版本控制的部署资源，不在运行时调用外网生成。

### 5.3 上传文档

复用现有分片上传机制，但 Office 文档使用独立的消费区域。上传完成后：

1. 校验扩展名和文件大小。
2. 生成文档记录。
3. 把文件移动到文档当前版本目录。
4. 创建第一个版本记录。
5. 把上传者设为所有者。

第一阶段允许的可编辑格式仅为 DOCX、XLSX、PPTX。旧格式 DOC、XLS、PPT 可以拒绝上传，或在后续版本中通过 ONLYOFFICE 转换后再进入编辑流程。

### 5.4 编辑和预览

- 所有者、管理员、编辑者使用 `edit` 模式。
- 只读用户使用 `view` 模式。
- 无权限用户返回 403。
- 编辑页面只承担编辑器容器和错误提示，不复制 ONLYOFFICE 工具栏功能。
- 用户关闭页面不等于立即完成保存；界面应提示“正在同步”或“已保存”状态。

### 5.5 下载和导出

- 原格式下载由 WebSystem 直接流式返回当前版本。
- 版本下载返回指定历史版本。
- PDF 导出由 WebSystem 调用 ONLYOFFICE 转换服务。
- PDF 转换结果可以短期缓存；当当前版本变化时缓存失效。
- 下载文件名必须经过安全清理，并使用数据库中的显示名称。

## 6. 权限模型

权限分为：

- `Owner`：编辑、重命名、邀请、撤销权限、删除、恢复版本。
- `Editor`：查看、编辑、下载。
- `Viewer`：查看、下载。

管理员拥有所有文档的 Owner 等效权限，但不改变数据库中的真实所有者。

默认规则：

- 创建者为 Owner。
- 未授权用户不可浏览文档。
- 邀请只允许 Owner 或管理员操作。
- 不提供匿名链接。
- 停用用户不再出现在协作者候选列表中。
- 已登录用户被停用后，下一次受保护请求必须重新检查数据库中的激活状态，不能只依赖旧 Cookie Claims。

## 7. 数据模型

### 7.1 OfficeDocuments

| 字段 | 类型 | 说明 |
|---|---|---|
| Id | int identity | 主键 |
| Title | nvarchar(260) | 显示名称，包含扩展名 |
| DocumentType | nvarchar(20) | `word`、`cell`、`slide` |
| FileExtension | nvarchar(16) | `docx`、`xlsx`、`pptx` |
| ContentType | nvarchar(160) | MIME 类型 |
| CurrentPath | nvarchar(500) | 当前版本相对路径 |
| FileSize | bigint | 当前版本大小 |
| CurrentVersion | int | 当前版本号 |
| EditorKey | nvarchar(128) | 当前编辑会话文档键 |
| CreatedBy | int | 创建者 |
| LastEditedBy | int null | 最后编辑者 |
| CreatedAt | datetime2 | 创建时间 |
| UpdatedAt | datetime2 | 更新时间 |
| IsDeleted | bit | 软删除标记 |
| DeletedAt | datetime2 null | 删除时间 |

`EditorKey` 必须在一次协作会话内保持稳定，使多个用户进入同一会话。状态 `6` 的强制保存发生在会话进行中，因此不得更换 Key；状态 `2` 表示会话完成并正式保存，此时保存成功后为下一次会话生成新 Key。执行版本恢复后同样生成新 Key。Key 不使用文件路径、用户输入或可预测的自增 ID，使用随机值或基于服务端密钥的不可逆摘要。

### 7.2 OfficeDocumentPermissions

| 字段 | 类型 | 说明 |
|---|---|---|
| DocumentId | int | 文档 |
| UserId | int | 用户 |
| AccessLevel | nvarchar(16) | `Owner`、`Editor`、`Viewer` |
| GrantedBy | int | 授权人 |
| GrantedAt | datetime2 | 授权时间 |

以 `(DocumentId, UserId)` 为联合主键。

### 7.3 OfficeDocumentVersions

| 字段 | 类型 | 说明 |
|---|---|---|
| Id | bigint identity | 主键 |
| DocumentId | int | 文档 |
| VersionNo | int | 文档内连续版本号 |
| StoredPath | nvarchar(500) | 版本文件相对路径 |
| FileSize | bigint | 文件大小 |
| SavedBy | int null | 触发保存的用户 |
| SaveReason | nvarchar(32) | `upload`、`session-save`、`force-save`、`restore` |
| OnlyOfficeKey | nvarchar(128) | 保存发生时使用的 Key |
| CreatedAt | datetime2 | 创建时间 |

以 `(DocumentId, VersionNo)` 建唯一索引。

### 7.4 OfficeDocumentSaveJobs

保存回调的文件下载和文件系统替换无法与 SQL Server 形成真正的分布式事务，因此使用独立保存任务记录状态：

| 字段 | 类型 | 说明 |
|---|---|---|
| Id | bigint identity | 主键 |
| DocumentId | int | 文档 |
| EditorKey | nvarchar(128) | 回调对应的协作会话 |
| CallbackStatus | int | ONLYOFFICE 状态 |
| IdempotencyKey | nvarchar(160) | 幂等键，唯一索引 |
| TempPath | nvarchar(500) null | 临时文件相对路径 |
| State | nvarchar(16) | `Pending`、`Completed`、`Failed` |
| ErrorMessage | nvarchar(1000) null | 清理敏感信息后的错误摘要 |
| CreatedAt | datetime2 | 创建时间 |
| CompletedAt | datetime2 null | 完成时间 |

`OfficeDocumentVersions` 只记录已完成且可恢复的版本；失败任务不得占用正式版本号或推动 `CurrentVersion`。

### 7.5 OfficeDocumentAuditLogs

记录创建、上传、重命名、邀请、撤权、下载、保存、导出、恢复、软删除和永久清理。日志只保存业务标识和结果，不保存 JWT、绝对路径或文件内容。

## 8. ONLYOFFICE 集成协议

### 8.1 编辑器配置

WebSystem 为每次打开编辑器生成配置：

- `document.fileType`
- `document.key`
- `document.title`
- `document.url`
- `document.permissions`
- `documentType`
- `editorConfig.callbackUrl`
- `editorConfig.user`
- `editorConfig.mode`
- `token`

整个配置对象使用共享密钥签名。ONLYOFFICE 和 WebSystem 必须使用一致的 JWT 密钥；密钥只通过服务器配置或环境变量注入，不写入源码、数据库和日志。

### 8.2 文件下载

ONLYOFFICE 通过 `document.url` 下载源文件。下载地址必须：

- 使用随机、限时、单用途令牌。
- 绑定文档 ID、当前版本和用途。
- 在服务端重新检查文档存在性和版本。
- 只允许 GET。
- 不接受客户端传入任意物理路径。

### 8.3 保存回调

WebSystem 接收 ONLYOFFICE callback，并按状态处理：

- `1`：文档仍在编辑，仅记录状态。
- `2`：文档已准备好正式保存；必须下载 `url` 中的编辑结果并创建正式版本。
- `3`：文档保存发生错误；记录错误并返回失败，不替换当前文件。
- `4`：文档关闭且没有变化；不创建版本。
- `6`：强制保存当前状态；下载文件并按策略创建版本。
- `7`：强制保存失败；记录错误并保留当前文件。

回调处理必须满足：

1. 校验 JWT。
2. 校验文档 ID、EditorKey 和当前会话。
3. 只允许从配置中的 ONLYOFFICE 内网地址下载结果，防止 SSRF。
4. 下载到 `temp/callbacks`。
5. 校验文件长度、扩展名和可读性。
6. 在数据库事务内预留新版本号。
7. 将旧当前文件复制或移动为历史版本。
8. 使用同卷原子替换更新当前文件。
9. 更新文档元数据并提交事务。
10. 返回 ONLYOFFICE 期望的 JSON 结果。

回调可能重复到达，因此以 `(DocumentId, EditorKey, status, result identity)` 或等效的幂等键防止重复创建版本。

### 8.4 保存策略

- 正式会话结束的状态 `2` 必须生成版本。
- 用户点击保存产生的状态 `6` 可以生成 `force-save` 版本。
- 为避免短时间大量版本，可对同一编辑会话的连续强制保存设置最小版本间隔。
- 正式保存失败时保留原当前版本，并把失败信息写入审计日志。
- 不依赖浏览器关闭事件完成保存。

## 9. 软删除与清理

文档删除采用两阶段策略：

1. 业务删除：设置 `IsDeleted=1`，从普通列表隐藏，并撤销新的编辑器配置生成。
2. 物理清理：由管理员触发的维护任务清理超过保留期的文件。

默认保留期为 30 天。恢复软删除文档时恢复权限和当前文件，不改变历史版本。

永久清理必须按数据库记录解析明确的文档目录，并校验最终路径位于配置的 Office 存储根目录下；不得对宽泛目录、工作区根目录或未解析变量执行递归删除。

## 10. 通知

新增通知类型：

- `office_invite_edit`
- `office_invite_view`
- `office_permission_changed`
- `office_version_restored`

通知链接统一跳转到文档详情或编辑页面。第一阶段不对每次自动保存发送通知，避免产生通知噪音。

删除旧通知类型：

- `document_invite`
- `document_mention`

## 11. 旧在线表格移除范围

删除以下功能和代码：

- `Pages/Documents.cshtml`、`Pages/Documents.cshtml.cs`
- `Pages/Document.cshtml`、`Pages/Document.cshtml.cs`
- `Hubs/DocumentHub.cs`
- `Program.cs` 中 `/api/documents/*`、`/documents/{id}/export`、`/ws/documents/*`
- `TableSocketHub`、表格请求 DTO 和表格导出辅助逻辑
- `WorkspaceService` 中所有 Document、Workbook、Cell、Mention 和 SpreadsheetML 导出方法及记录类型
- `AdminService` 和管理页面中的表格权限功能
- `site.js` 中标题编辑、Luckysheet、表格提及和表格协作代码
- Luckysheet、旧 SignalR 表格页面依赖及相关 CSS
- 旧表格测试和旧设计文档引用
- `Documents`、`DocumentCells`、`DocumentPermissions`、`DocumentMentions` 表
- `Notifications.DocumentId` 及旧表格通知分支；如果新 Office 通知仍需要文档外键，则改为 `OfficeDocumentId`

由于用户明确不要求保留旧表格记录，数据库升级脚本可以直接删除旧表和关联通知，不编写数据迁移。

## 12. 错误处理与降级

### 12.1 ONLYOFFICE 不可达

- 文档列表、权限、历史版本和原文件下载继续可用。
- 编辑按钮显示服务不可用提示，不加载空白 iframe。
- 健康检查失败不影响 WebSystem 主进程启动。
- 后台健康状态采用短时间缓存，避免每个页面请求都探测 ONLYOFFICE。

### 12.2 保存失败

- 不覆盖当前文件。
- 保留临时文件供短期诊断，随后由清理任务删除。
- 写审计日志和结构化应用日志。
- 编辑页显示“同步失败，请保留页面并联系管理员”。
- 管理员可以查看最近保存失败记录。

### 12.3 数据库成功但文件失败

文件操作和数据库事务无法形成真正的分布式事务，因此采用“临时文件 + OfficeDocumentSaveJobs + 补偿”：

- 保存任务先进入 `Pending` 状态。
- 文件原子替换及版本记录写入成功后，任务标记为 `Completed`。
- 失败则标记 `Failed`，不创建正式版本，当前版本号不前移。
- 启动时或维护任务扫描残留 Pending 项并补偿。

## 13. 安全设计

- ONLYOFFICE 配置、下载令牌和回调全部使用 JWT。
- WebSystem 和 ONLYOFFICE 之间使用内网 HTTPS。
- ONLYOFFICE 只允许访问 WebSystem 明确暴露的文件下载和回调地址。
- WebSystem 只允许从配置的 ONLYOFFICE 主机下载回调文件。
- 防止目录穿越：所有存储路径均由服务端生成并在根目录下解析验证。
- 上传文件使用扩展名白名单、大小限制和安全文件名。
- HTTP 响应设置正确的 `Content-Disposition` 和 MIME 类型。
- 日志不得记录 JWT、Cookie、密码、文件内容和完整回调下载 URL。
- 管理员修改用户角色、停用状态和权限后，受保护请求从数据库复核关键状态。

## 14. 部署设计

推荐部署拓扑：

- 现有 Windows 主机：WebSystem、SQL Server、Office 文件存储。
- 独立 Linux 虚拟机或 Docker 主机：ONLYOFFICE Docs Community Edition。
- 内网 DNS：
  - `websystem.internal`
  - `office.internal`
- 反向代理为两个服务提供 HTTPS。

配置项至少包括：

- `OnlyOffice:PublicUrl`
- `OnlyOffice:InternalUrl`
- `OnlyOffice:JwtSecret`
- `OnlyOffice:RequestTimeoutSeconds`
- `OnlyOffice:HealthCheckSeconds`
- `OfficeStorage:RootPath`
- `OfficeStorage:MaxFileBytes`
- `OfficeStorage:DeletedRetentionDays`
- `OfficeStorage:VersionRetentionCount`

备份必须同时覆盖 SQL Server 和 Office 文件存储，并在同一个维护窗口内生成一致性快照。

## 15. 测试策略

### 15.1 单元测试

- 权限矩阵。
- 文件类型和安全文件名。
- EditorKey 生成和换代。
- JWT 生成与验证。
- 回调状态分支。
- 回调幂等。
- 通知链接。
- 存储路径根目录校验。

### 15.2 集成测试

- 新建 DOCX、XLSX、PPTX。
- 上传并打开三个格式。
- ONLYOFFICE 下载源文件。
- 状态 2 正式保存。
- 状态 6 强制保存。
- 状态 3、7 保存失败。
- 创建历史版本并恢复。
- Viewer 无法编辑。
- Editor 无法管理权限。
- Owner 和管理员可以授权、删除和恢复。
- ONLYOFFICE 离线时原文件仍可下载。

### 15.3 浏览器验收

- 两个用户同时编辑同一个文档并看到对方修改。
- Word、Excel、PowerPoint 分别完成创建、编辑、保存、刷新和下载。
- 中文文件名、中文内容和常见字体显示正确。
- PDF 导出可打开。
- 关闭浏览器后最终版本在预期保存延迟后落盘。
- 保存失败和服务离线提示清晰。

### 15.4 部署验收

- 目标内网环境无外网时可完整运行。
- Windows 服务重启不丢文件。
- ONLYOFFICE 容器重启后文档仍可编辑。
- 数据库和文件恢复演练成功。
- 不超过 20 人的并发编辑压测通过。

## 16. 实施顺序

1. 增加新数据表、存储服务和配置模型。
2. 实现文档列表、新建、上传、权限和下载。
3. 部署 ONLYOFFICE 测试实例并完成 JWT、下载和回调闭环。
4. 实现嵌入式编辑、版本、恢复和 PDF 导出。
5. 增加通知、审计、健康检查和错误降级。
6. 完成自动化测试和双用户协同验收。
7. 删除旧在线表格代码、依赖、数据表和测试。
8. 更新离线部署包、数据库脚本和运维文档。

先建立新文档中心再删除旧表格入口，可以让开发期间始终保留一个可验证的基线；正式发布包中不保留旧在线表格功能。

## 17. 验收标准

- 项目中不存在 Luckysheet、旧表格页面、旧表格 API 和旧表格数据表。
- 用户使用现有 WebSystem 账号即可访问文档中心。
- DOCX、XLSX、PPTX 均能在内网创建、编辑、协同、保存和下载。
- 两名用户同时编辑同一文件时进入同一 ONLYOFFICE 会话。
- 每次正式保存能生成可下载、可恢复的版本。
- 权限在页面、下载接口、编辑配置和回调层均受到服务端校验。
- ONLYOFFICE 故障不会导致 WebSystem 论坛、通知或账号功能不可用。
- 所有自动化测试通过，Release 构建无错误。
- 离线部署说明包含 WebSystem、ONLYOFFICE、HTTPS、JWT、备份和恢复步骤。
