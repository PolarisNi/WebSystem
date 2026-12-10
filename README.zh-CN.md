# WebSystem — 内网论坛 / 知识库 / 文档平台

[![.NET Build & Test](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml/badge.svg)](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml)

[English](README.md) | **简体中文**

ASP.NET Core 8 / Razor Pages 内网平台，面向小团队日常协作：论坛发帖与公告、带在线表格编辑的文档中心、实时聊天、答题模块。

## 功能

- **论坛与公告**：支持图片/附件的发帖、公告、投票、帖子与评论点赞、通知
- **文档中心**：协作者邀请，可按标题/创建人/标签/日期搜索，浏览器内在线编辑表格（Luckysheet，单元格编辑实时同步），支持表格导出（.xls）、大文件分片上传
- **实时聊天**：基于 SignalR 的群聊与私聊，支持 @ 提醒、在线状态、附件、消息转发、撤回、已读回执与搜索
- **答题模块**：题库（Excel 导入、用户交题审核）、限时答题、排行榜、错题回顾
- **账号与权限**：Cookie 登录、角色、按文档授权（ACL）、PBKDF2 密码哈希，含用户/公告/答题配置管理后台
- **部署工具**：SQL Server 建表脚本、IIS / Windows 服务安装脚本、离线发布流程

## 技术栈

- .NET 8、ASP.NET Core Razor Pages、SignalR
- SQL Server（Microsoft.Data.SqlClient，手写数据层）
- xUnit 测试 76 个用例（`tests/WebSystem.Tests`）
- 原生 JS 前端（Luckysheet、CodeMirror、highlight.js）

## 快速开始

前置条件：.NET 8 SDK 和 SQL Server，Windows 环境（项目目标为 win-x64）。

```bash
# 1. 数据库：首次启动自动建库建表并初始化默认管理员（DbInitializer）；
#    database/*.sql 为同一套脚本，供手动/离线部署

# 2. 按需修改连接串
#    source/appsettings.json -> ConnectionStrings:Default
#    （默认本机 + Windows 集成安全）

# 3. 运行
dotnet run --project source/WebSystem.csproj

# 4. 测试
dotnet test tests/WebSystem.Tests/WebSystem.Tests.csproj
```

> **安全提示：** `database/02_SeedDefaultAdmin.sql` 会初始化一个默认管理员账号
> （工号 `000001`），密码以 PBKDF2 哈希存储，保证全新安装能登录。
> 首次登录后请立即修改默认密码，不要把未修改的种子账号暴露到不可控网络。

部署与离线发布流程见 `README_离线发布流程.md`，升级说明见 `docs/upgrade-notes.md`。

## 仓库结构

| 路径 | 内容 |
|---|---|
| `source/` | Web 应用（Pages、Hubs、Services、Data、wwwroot） |
| `database/` | SQL Server 建表与种子脚本 |
| `tests/WebSystem.Tests/` | xUnit 测试项目 |
| `tools/` | IIS / Windows 服务安装与启动脚本 |
| `docs/` | 设计说明、升级说明、表格评审 |
| `source/deployment/` | 离线部署包（SQL 副本、安装脚本、说明） |

## 许可证

[MIT](LICENSE)
