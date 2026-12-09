# WebSystem — 内网论坛 / 知识库 / 文档平台

[![.NET Build & Test](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml/badge.svg)](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml)

[English](README.md) | **简体中文**

ASP.NET Core 8 / Razor Pages 内网平台：论坛与公告、带在线表格编辑的文档中心、
实时聊天、答题模块，面向小团队的日常协作——发帖、文档、沟通都收在一处。

## 功能

- **论坛与公告** — 支持图片/附件的发帖、公告、评论
- **文档中心** — 文档管理带权限、版本、审计记录，浏览器内在线编辑表格（Luckysheet）
- **实时聊天** — 基于 SignalR，支持 @ 提醒与在线状态
- **答题模块** — 题库、限时答题、排行榜
- **账号与权限** — Cookie 登录、角色、按文档授权（ACL）、PBKDF2 密码哈希
- **部署工具** — SQL Server 建表脚本、IIS / Windows 服务安装脚本、离线发布流程

## 技术栈

- .NET 8、ASP.NET Core Razor Pages、SignalR
- SQL Server（Microsoft.Data.SqlClient，手写数据层）
- xUnit 测试（`tests/WebSystem.Tests`）
- 原生 JS 前端（Bootstrap、Luckysheet、CodeMirror）

## 快速开始

前置条件：.NET 8 SDK 和 SQL Server（开发可用 LocalDB）。

```bash
# 1. 创建数据库与表结构
#    依次运行 database/01_CreateDatabaseAndTables.sql、02_SeedDefaultAdmin.sql
#    （04_AddQuiz.sql / 05_AddChat.sql 补答题与聊天表结构）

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
| `source/` | Web 应用（Pages、Hubs、Services、Data） |
| `database/` | SQL Server 建表与种子脚本 |
| `tests/WebSystem.Tests/` | xUnit 测试项目 |
| `tools/` | IIS / Windows 服务安装与启动脚本 |
| `docs/` | 设计说明、升级说明、表格评审 |
| `source/deployment/` | 离线部署包说明 |

## 路线图

- 基于 ONLYOFFICE 的文档编辑（JWT 签名编辑会话，设计见 `docs/superpowers/`）
- AI 辅助的日志与文档摘要

## 许可证

[MIT](LICENSE)
