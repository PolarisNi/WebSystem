# Document SignalR Mentions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add SignalR-backed spreadsheet collaboration plus cell-level @ user mentions that create document notifications.

**Architecture:** Keep Luckysheet as the spreadsheet surface. Add an authenticated SignalR hub for document groups, editing presence, and remote workbook refresh notifications. Store cell mentions in SQL Server through `DocumentMentions`, sync them during workbook saves, and reuse the existing `Notifications` list with a new `document_mention` kind.

**Tech Stack:** ASP.NET Core 8 Razor Pages, Microsoft.AspNetCore.SignalR server, local SignalR browser client asset, SQL Server, existing Luckysheet client code.

---

### Task 1: Regression Tests

**Files:**
- Create: `tests/WebSystem.Tests/DocumentSignalRAndMentionTests.cs`
- Modify: `tests/WebSystem.Tests/NotificationLinkResolverTests.cs`

- [ ] Add tests that require `AddSignalR`, `MapHub<DocumentHub>`, local SignalR script loading, document mention markup, `DocumentMentions` schema, `document_mention` notification text, and `/Document/{id}` notification routing.
- [ ] Run `dotnet test tests/WebSystem.Tests/WebSystem.Tests.csproj --filter DocumentSignalRAndMentionTests` and verify failure before production edits.

### Task 2: Backend Collaboration and Mention Model

**Files:**
- Create: `source/Hubs/DocumentHub.cs`
- Modify: `source/Program.cs`
- Modify: `source/Data/DbInitializer.cs`
- Modify: `source/Services/WorkspaceService.cs`
- Modify: `source/Services/NotificationLinkResolver.cs`
- Modify: `source/Pages/Notifications.cshtml`

- [ ] Register SignalR in `Program.cs` and map `/hubs/documents`.
- [ ] Create `DocumentHub` with `JoinDocument`, `BeginCellEdit`, and `LeaveDocument` methods.
- [ ] Add `DocumentMentions` table migration to `DbInitializer`.
- [ ] Add document mention records and DTOs to `WorkspaceService`.
- [ ] Extend workbook save request with mentions and sync them transactionally.
- [ ] Insert `document_mention` notifications for newly-created mentions, excluding the actor.
- [ ] Update notification resolver and display text so document mentions jump to the mentioned spreadsheet.

### Task 3: Frontend Mentions and Collaboration UI

**Files:**
- Add: `source/wwwroot/lib/signalr/signalr.min.js`
- Modify: `source/Pages/Document.cshtml`
- Modify: `source/wwwroot/js/site.js`
- Modify: `source/wwwroot/css/site.css`

- [ ] Load local SignalR client on document pages.
- [ ] Add hidden mention picker, user detail card, and collaboration status panel to the spreadsheet page.
- [ ] Fetch mentionable users and existing document mentions.
- [ ] When the user types `@` in a selected cell, show the picker on the right with search.
- [ ] Selecting a user writes a compact visible token into the cell and stores structured mention metadata for saving.
- [ ] Clicking a mentioned cell opens a right-side user card with avatar, name, and employee number.
- [ ] Connect to the SignalR hub, join the current document group, broadcast editing status, and refresh remote workbook changes without a manual page reload.

### Task 4: Verification and Release Package

**Files:**
- Publish output: `publish/`
- Zip output: `..\WebSystem_Offline_Deploy_20260525_CleanDirectDeploy.zip`

- [ ] Run all tests.
- [ ] Run the app locally and verify the document page loads without console errors.
- [ ] Verify the SignalR route is available and the document page references the local client asset.
- [ ] Publish Release, smoke-test `/Login`, clean `bin`/`obj`, and recreate the deployment zip.
