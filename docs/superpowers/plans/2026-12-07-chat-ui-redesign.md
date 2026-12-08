# 即时聊天模块重构（钉钉式交互 + 发帖组件复用 + 进阶群管理）Implementation Plan

> **For agentic workers:** Steps use checkbox (`- [ ]`) syntax for tracking and follow TDD (Red → Green → Refactor).

**Goal:** 将即时聊天模块重构为与 WebSystem 视觉完全统一的类钉钉沉浸式双栏工作台，完整支持发帖富媒体/CodeMirror 代码块待发送托盘复用、消息撤回重编与单向删除、引用自动 `@` 与手动 `@` 悬浮跳转提醒、完整办公版右键菜单以及进阶群聊成员管理。

**Architecture:** 在保持现有 SQL Server + ADO.NET (`ChatService`) + SignalR (`ChatHub`) + Razor Pages (`Chat.cshtml`) 架构零破坏的前提下，通过幂等 SQL 扩展个性化会话状态（置顶/免打扰/手动未读/隐藏）、消息单向删除表、消息 `@` 提及表及单条消息图文码混排字段；后端新增纯规则校验、批量群管理、转让群主、解散群聊、`aroundId` 上下文定位及 `ReceiveMention` 实时事件；前端重构为无冗余顶栏的沉浸式双栏，复用 CodeMirror 与 `openImageLightbox`，并在 `site.js` 挂载跨页被 `@` 轻量浮窗跳转。

**Tech Stack:** ASP.NET Core 8 Razor Pages, SignalR, Microsoft.Data.SqlClient, CodeMirror 5, highlight.js, Vanilla ES6 + CSS Custom Properties, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-07-chat-ui-redesign.md`

---

### Task 1: 数据库幂等迁移脚本、数据模型与纯业务规则 (TDD)
- **Files:**
  - Modify: `tests/WebSystem.Tests/ChatModuleTests.cs`
  - Modify: `source/Data/ChatSchema.sql`
  - Modify: `database/05_AddChat.sql`
  - Modify: `source/deployment/05_AddChat.sql`
  - Modify: `source/Services/ChatModels.cs`
  - Modify: `source/Services/ChatRules.cs`
- **Deliverables:**
  - `ChatMembers` 幂等新增 `IsPinned`, `PinnedAt`, `IsMuted`, `ManualUnread`, `HiddenAt`；
  - `ChatMessages` 幂等新增 `CodeContent nvarchar(max) NULL`（支持文字+代码+多附件混排，同时向下兼容旧 `MessageType='code'` 消息）；
  - `ChatAttachments` 幂等新增 `SortOrder int NOT NULL DEFAULT 0`；
  - 新增 `ChatMessageDeletions` 与 `ChatMessageMentions` 表及索引；
  - `ChatRules` 新增混排消息摘要生成、`@` 提及解析校验、会话置顶排序与有效未读计算纯函数，单测先红后绿。

### Task 2: 聊天服务层、分片附件批量消费与 REST / SignalR 接口扩展
- **Files:**
  - Modify: `source/Services/ChunkUploadService.cs`
  - Modify: `source/Services/ChatService.cs`
  - Modify: `source/Hubs/ChatHub.cs`
  - Modify: `source/Program.cs`
  - Modify: `source/Pages/Chat.cshtml.cs`
  - Modify: `tests/WebSystem.Tests/ChatModuleTests.cs`
- **Deliverables:**
  - `ChunkUploadService.ConsumeChatAttachmentsAsync` 支持单条消息批量消费最多 9 张图片 + 多个文件；
  - `ChatService` 支持：
    - 发送混排消息（正文 + 代码块 + 多图/多文件 + 引用 + `@成员` / `@所有人`），自动恢复接收方的 `HiddenAt`；
    - `GetConversationsAsync` 返回 `IsPinned`, `PinnedAt`, `IsMuted`, `ManualUnread`, `UnreadMentionCount`, `FirstUnreadMentionMessageId`，过滤 `HiddenAt` 并按单用户删除记录动态回退最后一条摘要；
    - `GetTotalUnreadCountAsync` 计入 `ManualUnread` 并排除免打扰会话的普通未读（保留免打扰下的未读 `@` 计数）；
    - `GetMessagesAsync` 过滤 `ChatMessageDeletions`，支持 `aroundId` 上下文定位查询，返回 `CodeContent`, `MentionedUserIds`, `IsMentionAll`, `MentionsMe`；
    - `RecallMessageAsync` 返回撤回前文本 `RecalledContent`（仅返回给撤回调用者用于「重新编辑」），并清理该消息未读 `@`；
    - `DeleteMessageForUserAsync`（单向删除）；
    - 会话状态管理：`SetManualUnreadAsync`, `SetPinnedAsync`, `SetMutedAsync`, `HideConversationAsync`；
    - `@` 提及状态：`GetUnreadMentionIdsAsync`, `MarkMentionsReadAsync`；
    - 进阶群管理：`RemoveGroupMembersBatchAsync`, `TransferGroupOwnerAsync`, `DissolveGroupAsync`；
  - `Program.cs` 映射所有新增端点并通过 `IHubContext<ChatHub>` 广播 `ReceiveMention`, `ReceiveConversationUpdated`, `ReceiveGroupDissolved`；`Chat.cshtml.cs` 支持 `?conversationId=X&messageId=Y` 直达定位参数。

### Task 3: 聊天工作台视图重构、发帖组件复用与全站跨页 `@` 浮窗
- **Files:**
  - Modify: `source/Pages/Shared/_Layout.cshtml`
  - Modify: `source/Pages/Chat.cshtml`
  - Modify: `source/wwwroot/css/site.css`
  - Modify: `source/wwwroot/js/site.js`
  - Modify: `source/wwwroot/css/chat.css`
  - Modify: `source/wwwroot/js/chat.js`
  - Modify: `tests/WebSystem.Tests/ChatModuleTests.cs`
- **Deliverables:**
  - `_Layout.cshtml` 在聊天页一并加载 CodeMirror 样式与脚本；
  - `Chat.cshtml` 移除冗余 `.chat-sticky-bar`，实现沉浸式双栏 DOM、复用 `_ComposerCodeEditor` 语言体系与 CodeMirror 宿主、分类搜索表情面板、待发送托盘、引用条、`@` 成员浮层、`@ 有人@你` 悬浮胶囊、统一右键菜单、进阶群管理抽屉、双栏穿梭式新增/批量移出/建群弹窗、转让群主弹窗与确认弹窗；
  - `chat.css` 完全对齐 `site.css` 令牌与高保真原型样式（含移动端单栏响应式兼容）；
  - `chat.js` 完整实现所有交互逻辑与 SignalR 同步；
  - `site.js` 在非聊天页面监听 `ReceiveMention`，右上角弹出跨页被 `@` 轻量卡片，点击直达 `/Chat?conversationId=X&messageId=Y` 并滚动脉冲高亮。

### Task 4: 全量编译、单元测试与验收核对
- **Files:**
  - Test: `tests/WebSystem.Tests/ChatModuleTests.cs`
- **Deliverables:**
  - `dotnet build` 0 错误 0 警告；
  - `ChatModuleTests` 全量通过，逐条核对需求规格书 DoD 并输出 `walkthrough.md`。
