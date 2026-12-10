# WebSystem — Intranet Forum, Knowledge Base & Document Platform

[![.NET Build & Test](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml/badge.svg)](https://github.com/PolarisNi/WebSystem/actions/workflows/dotnet.yml)

**English** | [简体中文](README.zh-CN.md)

An ASP.NET Core 8 / Razor Pages intranet platform for a small team: forum posts and announcements, a document center with in-browser spreadsheet editing, real-time chat, and a quiz module.

## Features

- **Forum & announcements**: posts with images and file attachments, announcements, polls, likes on posts and comments, notifications
- **Document center**: collaborator invites, search by title / creator / tag / date, spreadsheet editing in the browser (Luckysheet) with live cell-edit updates, spreadsheet export (.xls), chunked large-file upload
- **Real-time chat**: SignalR-based group and private chat with @mentions, presence, attachments, message forwarding, recall, read receipts, and search
- **Quiz module**: question banks (Excel import, user-submitted questions with review), timed quizzes, leaderboards, wrong-answer review
- **Accounts & permissions**: cookie auth, roles, per-document ACLs, PBKDF2 password hashing, admin backend for users, announcements, and quiz settings
- **Deployment tooling**: SQL Server schema scripts, IIS / Windows Service install scripts, offline publish workflow

## Tech stack

- .NET 8, ASP.NET Core Razor Pages, SignalR
- SQL Server (Microsoft.Data.SqlClient, hand-written data layer)
- xUnit tests, 76 cases (`tests/WebSystem.Tests`)
- Vanilla JS front end (Luckysheet, CodeMirror, highlight.js)

## Quick start

Prerequisites: .NET 8 SDK and SQL Server, on Windows (the project targets win-x64).

```bash
# 1. Database: created automatically on first startup (DbInitializer,
#    including the default admin); database/*.sql are the same scripts
#    for manual or offline setup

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

Deployment and the offline publish workflow are described in `README_离线发布流程.md`; upgrade notes are in `docs/upgrade-notes.md`.

## Repository layout

| Path | Contents |
|---|---|
| `source/` | Web application (Pages, Hubs, Services, Data, wwwroot) |
| `database/` | SQL Server schema and seed scripts |
| `tests/WebSystem.Tests/` | xUnit test project |
| `tools/` | IIS / Windows Service install and start scripts |
| `docs/` | Design notes, upgrade notes, spreadsheet review |
| `source/deployment/` | Offline deployment package (SQL copies, install scripts, notes) |

## License

[MIT](LICENSE)
