# WebSystem — Intranet Forum, Knowledge Base & Document Platform

[![.NET Build & Test](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml/badge.svg)](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml)

An ASP.NET Core 8 / Razor Pages intranet platform that combines a forum and
announcement board, a document center with in-browser spreadsheet editing,
real-time chat, and a quiz module — built for a small engineering team that
needs one place for posts, documents, and day-to-day collaboration.

## Features

- **Forum & announcements** — posts with images/files, announcements, comments
- **Document center** — document management with permissions, versioning,
  audit trail, and spreadsheet editing in the browser (Luckysheet)
- **Real-time chat** — SignalR-based chat with mentions and presence
- **Quiz module** — question banks, timed quizzes, leaderboards
- **Accounts & permissions** — cookie auth, roles, per-document ACLs,
  PBKDF2 password hashing
- **Deployment tooling** — SQL Server schema scripts, IIS / Windows Service
  install scripts, offline publish workflow

## Tech stack

- .NET 8, ASP.NET Core Razor Pages, SignalR
- SQL Server (Microsoft.Data.SqlClient, hand-written data layer)
- xUnit tests (`tests/WebSystem.Tests`)
- Vanilla JS front end (Bootstrap, Luckysheet, CodeMirror)

## Quick start

Prerequisites: .NET 8 SDK and SQL Server (LocalDB works for development).

```bash
# 1. Create the database and schema
#    Run database/01_CreateDatabaseAndTables.sql, then 02_SeedDefaultAdmin.sql
#    (04_AddQuiz.sql / 05_AddChat.sql add the quiz and chat schemas)

# 2. Configure the connection string if needed
#    source/appsettings.json -> ConnectionStrings:Default
#    (defaults to localhost with Windows integrated security)

# 3. Run
dotnet run --project source/WebSystem.csproj

# 4. Test
dotnet test tests/WebSystem.Tests/WebSystem.Tests.csproj
```

> **Security note:** `database/02_SeedDefaultAdmin.sql` seeds a default
> administrator account (employee no. `000001`) with a PBKDF2-hashed default
> password so a fresh install can log in. Change that password immediately
> after first login, and do not expose an unmodified seed to a network you
> do not control.

## Repository layout

| Path | Contents |
|---|---|
| `source/` | Web application (Pages, Hubs, Services, Data) |
| `database/` | SQL Server schema and seed scripts |
| `tests/WebSystem.Tests/` | xUnit test project |
| `tools/` | IIS / Windows Service install and start scripts |
| `docs/` | Design notes, upgrade notes, spreadsheet review |
| `source/deployment/` | Offline deployment package notes |

## Roadmap

- ONLYOFFICE-based document editing with JWT-signed editor sessions
  (design in `docs/superpowers/`)
- AI-assisted log and document summarization

---

# WebSystem — 内网论坛 / 知识库 / 文档平台

ASP.NET Core 8 / Razor Pages 内网站点：论坛与公告、带在线表格编辑的文档中心、
实时聊天、答题模块，面向小团队的日常协作。

- 业务代码在 `source/`，数据库脚本在 `database/`，测试在 `tests/WebSystem.Tests/`
- 本地检查：`dotnet test tests/WebSystem.Tests/WebSystem.Tests.csproj`
- 部署与离线发布流程见 `README_离线发布流程.md`，升级说明见 `docs/upgrade-notes.md`
- 默认管理员（工号 `000001`）由 `database/02_SeedDefaultAdmin.sql` 初始化，
  首次登录后请立即修改默认密码
