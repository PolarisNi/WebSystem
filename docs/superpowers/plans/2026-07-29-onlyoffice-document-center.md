# ONLYOFFICE Document Center Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the legacy Luckysheet spreadsheet feature with a WebSystem-managed document center that embeds ONLYOFFICE Docs Community Edition for DOCX, XLSX, and PPTX editing, collaboration, versioning, download, and PDF export.

**Architecture:** WebSystem remains the document manager, identity provider, permission authority, file store, version store, notification source, and audit source. ONLYOFFICE Docs runs as an independent intranet service and receives short-lived JWT-signed editor configurations, downloads source files through tokenized WebSystem URLs, and posts save callbacks to an idempotent WebSystem save pipeline.

**Tech Stack:** .NET 8 Razor Pages, Microsoft.Data.SqlClient 5.2.2, System.IdentityModel.Tokens.Jwt 8.14.0, SQL Server, local NTFS storage, ONLYOFFICE Docs Community Edition 9.x, xUnit 2.5.3, Docker/Linux for ONLYOFFICE.

## Global Constraints

- Simultaneous Office editors must remain at or below 20 users.
- Editable formats are exactly DOCX, XLSX, and PPTX in phase one.
- Do not migrate or retain legacy Luckysheet document data.
- WebSystem remains the only source of users, permissions, files, versions, notifications, and audit records.
- ONLYOFFICE must be independently deployable and independently unavailable without taking down forum, account, notification, or original-file download functions.
- Store Office binary files outside the application publish directory and store only relative paths in SQL Server.
- Use JWT on editor configuration and callback traffic; never log secrets, cookies, JWTs, full callback download URLs, or file content.
- Use temporary files and same-volume atomic replacement for every callback save.
- Use soft deletion with a 30-day physical-retention window.
- Do not add anonymous links, public sharing, LDAP, SSO, Office macro execution, or Office-body full-text search.
- Keep existing Razor Pages and direct `Microsoft.Data.SqlClient` patterns; do not introduce an ORM.
- The current deployment package is not a Git worktree. Commit steps are execution checkpoints: run them only after the work is moved into a Git repository; otherwise record that the checkpoint was skipped.

---

## Planned File Structure

Create focused Office components instead of extending the existing 2,000-line `WorkspaceService`:

```text
source/
  Data/
    DbInitializer.cs                         # Office schema and legacy schema removal
  Services/
    Office/
      OfficeOptions.cs                       # Storage/integration configuration
      OfficeModels.cs                        # Office records, enums, commands
      OfficeDocumentRepository.cs            # Metadata, versions, save jobs, audit SQL
      OfficePermissionService.cs             # Effective permission checks and grants
      OfficeStorageService.cs                # Safe paths, templates, atomic file/version operations
      OfficeUploadService.cs                 # Consume uploaded Office files
      OnlyOfficeJwtService.cs                # JWT creation and validation
      OnlyOfficeEditorService.cs             # Editor config and health status
      OnlyOfficeCallbackService.cs           # Idempotent callback/save pipeline
      OnlyOfficeConversionService.cs         # PDF conversion and cache invalidation
      OfficeCleanupService.cs                # Deleted files, failed jobs, temp cleanup
  Pages/
    OfficeDocuments.cshtml
    OfficeDocuments.cshtml.cs                # Search, create, upload, soft delete
    OfficeDocument.cshtml
    OfficeDocument.cshtml.cs                 # Embedded editor or offline fallback
    OfficeVersions.cshtml
    OfficeVersions.cshtml.cs                 # Version list, download, restore
    OfficePermissions.cshtml
    OfficePermissions.cshtml.cs              # Owner/admin sharing UI
  wwwroot/
    office-templates/
      blank.docx
      blank.xlsx
      blank.pptx
  Program.cs                                 # DI, download, callback, conversion endpoints
  appsettings.json                           # Safe non-secret defaults

tests/WebSystem.Tests/
  OfficeSchemaTests.cs
  OfficePathSafetyTests.cs
  OfficePermissionTests.cs
  OnlyOfficeJwtTests.cs
  OnlyOfficeCallbackTests.cs
  OfficePageMarkupTests.cs
  LegacySpreadsheetRemovalTests.cs

database/
  04_ReplaceLegacyDocumentsWithOfficeCenter.sql

tools/
  docker-compose.onlyoffice.yml
  Test-OnlyOfficeConnection.ps1

README_OfflineDeploy.md
```

---

### Task 1: Add Office Configuration and Domain Contracts

**Files:**
- Modify: `source/WebSystem.csproj`
- Create: `source/Services/Office/OfficeOptions.cs`
- Create: `source/Services/Office/OfficeModels.cs`
- Modify: `source/appsettings.json`
- Test: `tests/WebSystem.Tests/OfficeConfigurationTests.cs`

**Interfaces:**
- Produces: `OfficeStorageOptions`, `OnlyOfficeOptions`, `OfficeAccessLevel`, `OfficeDocumentType`, `OfficeDocumentRecord`, `OfficeDocumentSummary`, `OfficeDocumentVersionRecord`, `OnlyOfficeCallbackRequest`.
- Consumes: existing `CurrentUser`.

- [ ] **Step 1: Write the failing configuration test**

```csharp
using Microsoft.Extensions.Configuration;
using WebSystem.Services.Office;

namespace WebSystem.Tests;

public sealed class OfficeConfigurationTests
{
    [Fact]
    public void OfficeDefaultsAreSafeAndExplicit()
    {
        var storage = new OfficeStorageOptions();
        var onlyOffice = new OnlyOfficeOptions();

        Assert.Equal(512L * 1024 * 1024, storage.MaxFileBytes);
        Assert.Equal(30, storage.DeletedRetentionDays);
        Assert.Equal(100, storage.VersionRetentionCount);
        Assert.Equal(60, onlyOffice.RequestTimeoutSeconds);
        Assert.Equal(30, onlyOffice.HealthCheckSeconds);
    }

    [Theory]
    [InlineData(".docx", OfficeDocumentType.Word)]
    [InlineData(".xlsx", OfficeDocumentType.Cell)]
    [InlineData(".pptx", OfficeDocumentType.Slide)]
    public void SupportedExtensionsMapToDocumentTypes(string extension, OfficeDocumentType expected)
    {
        Assert.True(OfficeFileTypes.TryGetDocumentType(extension, out var actual));
        Assert.Equal(expected, actual);
    }
}
```

- [ ] **Step 2: Run the test and verify the missing-type failure**

Run:

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficeConfigurationTests
```

Expected: FAIL because `WebSystem.Services.Office` types do not exist.

- [ ] **Step 3: Add the pinned JWT dependency**

Add to `source/WebSystem.csproj`:

```xml
<PackageReference Include="System.IdentityModel.Tokens.Jwt" Version="8.14.0" />
```

- [ ] **Step 4: Implement configuration and type mapping**

Create `OfficeOptions.cs`:

```csharp
namespace WebSystem.Services.Office;

public sealed class OfficeStorageOptions
{
    public string RootPath { get; set; } = @"D:\WebSystemData\office";
    public long MaxFileBytes { get; set; } = 512L * 1024 * 1024;
    public int DeletedRetentionDays { get; set; } = 30;
    public int VersionRetentionCount { get; set; } = 100;
}

public sealed class OnlyOfficeOptions
{
    public string PublicUrl { get; set; } = "";
    public string InternalUrl { get; set; } = "";
    public string JwtSecret { get; set; } = "";
    public int RequestTimeoutSeconds { get; set; } = 60;
    public int HealthCheckSeconds { get; set; } = 30;
    public int ForceSaveMinVersionIntervalSeconds { get; set; } = 60;
}
```

Create the core contracts in `OfficeModels.cs`:

```csharp
namespace WebSystem.Services.Office;

public enum OfficeAccessLevel { None, Viewer, Editor, Owner }
public enum OfficeDocumentType { Word, Cell, Slide }
public enum OfficeSaveJobState { Pending, Completed, Failed }

public static class OfficeFileTypes
{
    private static readonly IReadOnlyDictionary<string, OfficeDocumentType> Types =
        new Dictionary<string, OfficeDocumentType>(StringComparer.OrdinalIgnoreCase)
        {
            [".docx"] = OfficeDocumentType.Word,
            [".xlsx"] = OfficeDocumentType.Cell,
            [".pptx"] = OfficeDocumentType.Slide
        };

    public static bool TryGetDocumentType(string extension, out OfficeDocumentType type)
        => Types.TryGetValue(extension, out type);
}

public sealed record OfficeDocumentRecord(
    int Id, string Title, OfficeDocumentType DocumentType, string FileExtension,
    string ContentType, string CurrentPath, long FileSize, int CurrentVersion,
    string EditorKey, int CreatedBy, int? LastEditedBy, DateTime CreatedAt,
    DateTime UpdatedAt, bool IsDeleted, DateTime? DeletedAt);

public sealed record OfficeDocumentSummary(
    int Id, string Title, OfficeDocumentType DocumentType, long FileSize,
    int CurrentVersion, string OwnerName, string? LastEditorName,
    DateTime UpdatedAt, OfficeAccessLevel AccessLevel);

public sealed record OfficeDocumentVersionRecord(
    long Id, int DocumentId, int VersionNo, string StoredPath, long FileSize,
    int? SavedBy, string SaveReason, string OnlyOfficeKey, DateTime CreatedAt);

public sealed record OnlyOfficeCallbackRequest(
    int Status, string? Url, string? ChangesUrl, string? Key,
    IReadOnlyList<string>? Users, int? ForceSaveType);
```

- [ ] **Step 5: Add safe, non-secret configuration defaults**

Add to `source/appsettings.json`:

```json
"OfficeStorage": {
  "RootPath": "D:\\WebSystemData\\office",
  "MaxFileBytes": 536870912,
  "DeletedRetentionDays": 30,
  "VersionRetentionCount": 100
},
"OnlyOffice": {
  "PublicUrl": "https://office.internal",
  "InternalUrl": "https://office.internal",
  "JwtSecret": "",
  "RequestTimeoutSeconds": 60,
  "HealthCheckSeconds": 30,
  "ForceSaveMinVersionIntervalSeconds": 60
}
```

- [ ] **Step 6: Run the focused and full test suites**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficeConfigurationTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: focused PASS; full suite remains at 21 existing tests plus the new tests, with zero failures.

- [ ] **Step 7: Commit checkpoint**

```bash
git add source/WebSystem.csproj source/appsettings.json source/Services/Office tests/WebSystem.Tests/OfficeConfigurationTests.cs
git commit -m "feat: add office document configuration contracts"
```

---

### Task 2: Add the Office Database Schema and Repository

**Files:**
- Modify: `source/Data/DbInitializer.cs`
- Create: `source/Services/Office/OfficeDocumentRepository.cs`
- Create: `database/04_ReplaceLegacyDocumentsWithOfficeCenter.sql`
- Test: `tests/WebSystem.Tests/OfficeSchemaTests.cs`

**Interfaces:**
- Consumes: `AppDb`, Task 1 records and enums.
- Produces: `OfficeDocumentRepository.SearchAsync`, `GetAsync`, `CreateAsync`, `AddVersionAsync`, `CreateSaveJobAsync`, `CompleteSaveJobAsync`, `FailSaveJobAsync`, `AddAuditAsync`.

- [ ] **Step 1: Write a failing schema contract test**

```csharp
namespace WebSystem.Tests;

public sealed class OfficeSchemaTests
{
    [Fact]
    public void InitializerDefinesEveryOfficeTableAndIndex()
    {
        var sql = File.ReadAllText(Path.Combine(RepoRoot(), "source", "Data", "DbInitializer.cs"));

        Assert.Contains("CREATE TABLE OfficeDocuments", sql);
        Assert.Contains("CREATE TABLE OfficeDocumentPermissions", sql);
        Assert.Contains("CREATE TABLE OfficeDocumentVersions", sql);
        Assert.Contains("CREATE TABLE OfficeDocumentSaveJobs", sql);
        Assert.Contains("CREATE TABLE OfficeDocumentAuditLogs", sql);
        Assert.Contains("UX_OfficeDocumentVersions_DocumentVersion", sql);
        Assert.Contains("UX_OfficeDocumentSaveJobs_IdempotencyKey", sql);
    }

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
```

- [ ] **Step 2: Run the schema test and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficeSchemaTests
```

Expected: FAIL because the Office tables are absent.

- [ ] **Step 3: Add idempotent Office schema creation**

Add idempotent T-SQL to both `DbInitializer.SchemaSql` and `database/04_ReplaceLegacyDocumentsWithOfficeCenter.sql`. Use these exact tables:

```sql
CREATE TABLE OfficeDocuments(
    Id int IDENTITY(1,1) PRIMARY KEY,
    Title nvarchar(260) NOT NULL,
    DocumentType nvarchar(20) NOT NULL,
    FileExtension nvarchar(16) NOT NULL,
    ContentType nvarchar(160) NOT NULL,
    CurrentPath nvarchar(500) NOT NULL,
    FileSize bigint NOT NULL,
    CurrentVersion int NOT NULL DEFAULT 1,
    EditorKey nvarchar(128) NOT NULL,
    CreatedBy int NOT NULL,
    LastEditedBy int NULL,
    CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    IsDeleted bit NOT NULL DEFAULT 0,
    DeletedAt datetime2 NULL
);
CREATE INDEX IX_OfficeDocuments_UpdatedAt ON OfficeDocuments(IsDeleted, UpdatedAt DESC);
CREATE INDEX IX_OfficeDocuments_CreatedBy ON OfficeDocuments(CreatedBy);

CREATE TABLE OfficeDocumentPermissions(
    DocumentId int NOT NULL,
    UserId int NOT NULL,
    AccessLevel nvarchar(16) NOT NULL,
    GrantedBy int NOT NULL,
    GrantedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_OfficeDocumentPermissions PRIMARY KEY(DocumentId, UserId)
);

CREATE TABLE OfficeDocumentVersions(
    Id bigint IDENTITY(1,1) PRIMARY KEY,
    DocumentId int NOT NULL,
    VersionNo int NOT NULL,
    StoredPath nvarchar(500) NOT NULL,
    FileSize bigint NOT NULL,
    SavedBy int NULL,
    SaveReason nvarchar(32) NOT NULL,
    OnlyOfficeKey nvarchar(128) NOT NULL,
    CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
CREATE UNIQUE INDEX UX_OfficeDocumentVersions_DocumentVersion
ON OfficeDocumentVersions(DocumentId, VersionNo);

CREATE TABLE OfficeDocumentSaveJobs(
    Id bigint IDENTITY(1,1) PRIMARY KEY,
    DocumentId int NOT NULL,
    EditorKey nvarchar(128) NOT NULL,
    CallbackStatus int NOT NULL,
    IdempotencyKey nvarchar(160) NOT NULL,
    TempPath nvarchar(500) NULL,
    State nvarchar(16) NOT NULL,
    ErrorMessage nvarchar(1000) NULL,
    CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CompletedAt datetime2 NULL
);
CREATE UNIQUE INDEX UX_OfficeDocumentSaveJobs_IdempotencyKey
ON OfficeDocumentSaveJobs(IdempotencyKey);

CREATE TABLE OfficeDocumentAuditLogs(
    Id bigint IDENTITY(1,1) PRIMARY KEY,
    DocumentId int NULL,
    ActorId int NULL,
    Action nvarchar(48) NOT NULL,
    Result nvarchar(16) NOT NULL,
    Detail nvarchar(1000) NULL,
    CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
CREATE INDEX IX_OfficeDocumentAuditLogs_DocumentCreated
ON OfficeDocumentAuditLogs(DocumentId, CreatedAt DESC);
```

Add named foreign keys to `Users` and Office tables after table creation, guarded through `sys.foreign_keys`.

- [ ] **Step 4: Implement repository method signatures and parameterized SQL**

Create `OfficeDocumentRepository.cs` with these public methods:

```csharp
public sealed class OfficeDocumentRepository(AppDb db)
{
    public Task<IReadOnlyList<OfficeDocumentSummary>> SearchAsync(
        CurrentUser user, string? query, string? type, CancellationToken cancellationToken = default);

    public Task<OfficeDocumentRecord?> GetAsync(
        int documentId, CancellationToken cancellationToken = default);

    public Task<int> CreateAsync(
        string title, OfficeDocumentType type, string extension, string contentType,
        string currentPath, long fileSize, string editorKey, CurrentUser owner,
        CancellationToken cancellationToken = default);

    public Task<IReadOnlyList<OfficeDocumentVersionRecord>> GetVersionsAsync(
        int documentId, CancellationToken cancellationToken = default);

    public Task<long?> CreateSaveJobAsync(
        int documentId, string editorKey, int status, string idempotencyKey,
        CancellationToken cancellationToken = default);

    public Task CompleteSaveJobAsync(
        long saveJobId, int nextVersion, string currentPath, string versionPath,
        long fileSize, int? savedBy, string saveReason, string nextEditorKey,
        CancellationToken cancellationToken = default);

    public Task FailSaveJobAsync(
        long saveJobId, string errorMessage, CancellationToken cancellationToken = default);

    public Task AddAuditAsync(
        int? documentId, int? actorId, string action, string result, string? detail,
        CancellationToken cancellationToken = default);
}
```

`CreateAsync` must insert the document, Owner permission, initial version, and audit row in one SQL transaction.

- [ ] **Step 5: Run schema and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficeSchemaTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 6: Commit checkpoint**

```bash
git add source/Data/DbInitializer.cs source/Services/Office/OfficeDocumentRepository.cs database/04_ReplaceLegacyDocumentsWithOfficeCenter.sql tests/WebSystem.Tests/OfficeSchemaTests.cs
git commit -m "feat: add office document schema and repository"
```

---

### Task 3: Implement Safe Office File Storage and Templates

**Files:**
- Create: `source/Services/Office/OfficeStorageService.cs`
- Create: `source/wwwroot/office-templates/blank.docx`
- Create: `source/wwwroot/office-templates/blank.xlsx`
- Create: `source/wwwroot/office-templates/blank.pptx`
- Test: `tests/WebSystem.Tests/OfficePathSafetyTests.cs`

**Interfaces:**
- Consumes: `IOptions<OfficeStorageOptions>`, `IWebHostEnvironment`.
- Produces: `ResolveCurrentPath`, `ResolveVersionPath`, `CreateFromTemplateAsync`, `MoveUploadedFileAsync`, `StageCallbackAsync`, `CommitCallbackAsync`, `MoveToTrashAsync`, `RestoreVersionAsync`.

- [ ] **Step 1: Write failing path-safety tests**

```csharp
[Fact]
public void ResolveRelativePathRejectsTraversal()
{
    using var fixture = OfficeStorageFixture.Create();
    Assert.Throws<InvalidOperationException>(() =>
        fixture.Service.ResolveRelativePath(@"..\..\Windows\system.ini"));
}

[Fact]
public void CurrentAndVersionPathsStayInsideConfiguredRoot()
{
    using var fixture = OfficeStorageFixture.Create();
    var current = fixture.Service.GetCurrentRelativePath(42, ".docx");
    var version = fixture.Service.GetVersionRelativePath(42, 3, ".docx");

    Assert.Equal(@"current\42\current.docx", current);
    Assert.Equal(@"versions\42\000003.docx", version);
    Assert.StartsWith(fixture.Root, fixture.Service.ResolveRelativePath(current));
}
```

- [ ] **Step 2: Run the test and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficePathSafetyTests
```

Expected: FAIL because `OfficeStorageService` is absent.

- [ ] **Step 3: Implement root-checked path resolution**

```csharp
public string ResolveRelativePath(string relativePath)
{
    if (Path.IsPathRooted(relativePath))
        throw new InvalidOperationException("Office storage paths must be relative.");

    var root = Path.GetFullPath(options.RootPath);
    var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
    var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Office storage path escapes its configured root.");

    return fullPath;
}
```

Implement same-volume callback commit with `File.Move(temp, destination, true)`, after copying the prior current file to the version path. Do not recursively delete any directory outside the resolved document-specific trash or temp directory.

- [ ] **Step 4: Add valid minimal Office templates**

Generate the three templates once with Microsoft Office or LibreOffice, store them in `source/wwwroot/office-templates`, and validate them as ZIP packages containing:

```text
blank.docx -> [Content_Types].xml and word/document.xml
blank.xlsx -> [Content_Types].xml and xl/workbook.xml
blank.pptx -> [Content_Types].xml and ppt/presentation.xml
```

Add test assertions using `ZipArchive` for each expected entry.

- [ ] **Step 5: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficePathSafetyTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 6: Commit checkpoint**

```bash
git add source/Services/Office/OfficeStorageService.cs source/wwwroot/office-templates tests/WebSystem.Tests/OfficePathSafetyTests.cs
git commit -m "feat: add safe office file storage"
```

---

### Task 4: Implement Permissions and Active-Account Revalidation

**Files:**
- Create: `source/Services/Office/OfficePermissionService.cs`
- Create: `source/Services/ActiveAccountService.cs`
- Modify: `source/Program.cs:73-104`
- Test: `tests/WebSystem.Tests/OfficePermissionTests.cs`

**Interfaces:**
- Consumes: `AppDb`, `CurrentUser`, `OfficeAccessLevel`.
- Produces: `GetAccessAsync`, `RequireViewAsync`, `RequireEditAsync`, `RequireManageAsync`, `SetAccessAsync`, `RemoveAccessAsync`, `ActiveAccountService.IsActiveAsync`.

- [ ] **Step 1: Write failing pure permission-matrix tests**

Extract the effective-level rule into a pure method and test it:

```csharp
[Theory]
[InlineData(true, false, OfficeAccessLevel.None, OfficeAccessLevel.Owner)]
[InlineData(false, true, OfficeAccessLevel.Viewer, OfficeAccessLevel.Owner)]
[InlineData(false, false, OfficeAccessLevel.Editor, OfficeAccessLevel.Editor)]
[InlineData(false, false, OfficeAccessLevel.None, OfficeAccessLevel.None)]
public void EffectiveAccessFollowsAdminOwnerStoredRule(
    bool isAdmin, bool isOwner, OfficeAccessLevel stored, OfficeAccessLevel expected)
{
    Assert.Equal(expected, OfficePermissionService.ResolveEffectiveAccess(isAdmin, isOwner, stored));
}
```

- [ ] **Step 2: Run the test and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficePermissionTests
```

Expected: FAIL because the permission service is absent.

- [ ] **Step 3: Implement the permission service**

```csharp
public static OfficeAccessLevel ResolveEffectiveAccess(
    bool isAdmin, bool isOwner, OfficeAccessLevel stored)
    => isAdmin || isOwner ? OfficeAccessLevel.Owner : stored;

public async Task<bool> CanEditAsync(int documentId, CurrentUser user, CancellationToken ct = default)
    => await GetAccessAsync(documentId, user, ct) >= OfficeAccessLevel.Editor;

public async Task<bool> CanManageAsync(int documentId, CurrentUser user, CancellationToken ct = default)
    => await GetAccessAsync(documentId, user, ct) == OfficeAccessLevel.Owner;
```

Use one parameterized SQL query joining `OfficeDocuments`, `OfficeDocumentPermissions`, and `Users`, and exclude soft-deleted documents unless an administrator is explicitly using the restore flow.

- [ ] **Step 4: Revalidate active accounts on protected requests**

Create:

```csharp
public sealed class ActiveAccountService(AppDb db)
{
    public async Task<bool> IsActiveAsync(int userId, CancellationToken ct = default)
    {
        await using var connection = db.OpenConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IsActive FROM Users WHERE Id = @UserId";
        command.Parameters.AddWithValue("@UserId", userId);
        return Convert.ToBoolean(await command.ExecuteScalarAsync(ct));
    }
}
```

Add middleware after authentication and before authorization. If an authenticated account is no longer active, sign out the cookie and redirect page requests to `/Login`; API requests return 401.

- [ ] **Step 5: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficePermissionTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 6: Commit checkpoint**

```bash
git add source/Services/Office/OfficePermissionService.cs source/Services/ActiveAccountService.cs source/Program.cs tests/WebSystem.Tests/OfficePermissionTests.cs
git commit -m "feat: enforce office permissions and active accounts"
```

---

### Task 5: Build Document List, Creation, Upload, and Soft Delete

**Files:**
- Create: `source/Services/Office/OfficeUploadService.cs`
- Create: `source/Pages/OfficeDocuments.cshtml`
- Create: `source/Pages/OfficeDocuments.cshtml.cs`
- Modify: `source/Services/ChunkUploadService.cs`
- Modify: `source/Pages/Shared/_Layout.cshtml:38-63`
- Test: `tests/WebSystem.Tests/OfficePageMarkupTests.cs`

**Interfaces:**
- Consumes: repository, storage, permission service, current user, existing chunk upload sessions.
- Produces: `/OfficeDocuments`, `ConsumeOfficeDocumentAsync`, create/upload/delete Razor handlers.

- [ ] **Step 1: Write failing page-contract tests**

```csharp
[Fact]
public void DocumentCenterProvidesRequiredEntryPoints()
{
    var page = ReadRepoFile("source", "Pages", "OfficeDocuments.cshtml");
    Assert.Contains("新建 Word", page);
    Assert.Contains("新建 Excel", page);
    Assert.Contains("新建 PowerPoint", page);
    Assert.Contains("asp-page-handler=\"Upload\"", page);
    Assert.Contains("asp-page-handler=\"Delete\"", page);
}

[Fact]
public void MainNavigationUsesDocumentCenterInsteadOfLegacyTables()
{
    var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");
    Assert.Contains("文档中心", layout);
    Assert.Contains("asp-page=\"/OfficeDocuments\"", layout);
}
```

- [ ] **Step 2: Run the test and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficePageMarkupTests
```

Expected: FAIL because the page does not exist.

- [ ] **Step 3: Add Office consumption to chunk uploads**

Add:

```csharp
public Task<ConsumedOfficeUpload> ConsumeOfficeDocumentAsync(
    string uploadId, CurrentUser user, CancellationToken cancellationToken = default)
```

The method must accept only DOCX/XLSX/PPTX, move the completed session into Office storage staging, and return original name, staged relative path, content type, size, and document type. Do not expose the existing private `ConsumedUpload` record.

- [ ] **Step 4: Implement page handlers**

`OfficeDocumentsModel` exposes:

```csharp
public Task OnGetAsync();
public Task<IActionResult> OnPostCreateAsync(string documentType, string title);
public Task<IActionResult> OnPostUploadAsync(string uploadId);
public Task<IActionResult> OnPostDeleteAsync(int id);
```

Creation copies the matching template, creates a random editor key with `RandomNumberGenerator.GetBytes(24)`, inserts initial metadata/version/Owner permission, and redirects to `/OfficeDocument/{id}`.

Soft delete requires Owner-equivalent access, sets `IsDeleted`, writes an audit event, and moves the document directory to its document-specific trash location.

- [ ] **Step 5: Build the list UI**

Render search, type filter, owner, update time, effective access, file size, edit/view button, version link, permission link for owners, download, and delete confirmation. Use existing CSS classes before adding new styles.

- [ ] **Step 6: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficePageMarkupTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 7: Commit checkpoint**

```bash
git add source/Services/Office/OfficeUploadService.cs source/Services/ChunkUploadService.cs source/Pages/OfficeDocuments.cshtml source/Pages/OfficeDocuments.cshtml.cs source/Pages/Shared/_Layout.cshtml tests/WebSystem.Tests/OfficePageMarkupTests.cs
git commit -m "feat: add office document center"
```

---

### Task 6: Add JWT and ONLYOFFICE Editor Configuration

**Files:**
- Create: `source/Services/Office/OnlyOfficeJwtService.cs`
- Create: `source/Services/Office/OnlyOfficeEditorService.cs`
- Create: `source/Pages/OfficeDocument.cshtml`
- Create: `source/Pages/OfficeDocument.cshtml.cs`
- Modify: `source/Program.cs`
- Test: `tests/WebSystem.Tests/OnlyOfficeJwtTests.cs`
- Test: `tests/WebSystem.Tests/OfficeEditorConfigurationTests.cs`

**Interfaces:**
- Consumes: `OnlyOfficeOptions`, repository, permission service, current user.
- Produces: `CreateToken`, `ValidateToken`, `CreateEditorConfigurationAsync`, embedded editor page.

- [ ] **Step 1: Write failing JWT tests**

```csharp
[Fact]
public void SignedTokenRoundTripsRequiredClaims()
{
    var service = JwtFixture.Create("a-secret-with-at-least-32-characters");
    var token = service.CreateToken(new Dictionary<string, object>
    {
        ["documentId"] = 42,
        ["purpose"] = "callback"
    }, TimeSpan.FromMinutes(10));

    var claims = service.ValidateToken(token);
    Assert.Equal("42", claims["documentId"]);
    Assert.Equal("callback", claims["purpose"]);
}

[Fact]
public void TokenSignedWithDifferentSecretIsRejected()
{
    var token = JwtFixture.Create("a-secret-with-at-least-32-characters")
        .CreateToken(new Dictionary<string, object> { ["documentId"] = 42 }, TimeSpan.FromMinutes(10));

    Assert.Throws<SecurityTokenException>(() =>
        JwtFixture.Create("a-different-secret-with-32-characters").ValidateToken(token));
}
```

- [ ] **Step 2: Run tests and verify missing implementation**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter "OnlyOfficeJwtTests|OfficeEditorConfigurationTests"
```

Expected: FAIL because JWT/editor services are absent.

- [ ] **Step 3: Implement HS256 JWT through the pinned library**

Use `SymmetricSecurityKey`, `SigningCredentials`, `JwtSecurityTokenHandler`, validate issuer/signing key/lifetime, require a 32-character minimum secret, and allow 30 seconds clock skew.

- [ ] **Step 4: Implement typed editor configuration**

`CreateEditorConfigurationAsync(int documentId, CurrentUser user, CancellationToken ct)` must:

1. Reject missing/deleted documents.
2. Resolve effective access.
3. Set `mode=view` for Viewer and `mode=edit` for Editor/Owner.
4. Generate a 10-minute download token bound to document ID and current version.
5. Generate a callback token bound to document ID and current EditorKey.
6. Use `DocumentType` values `word`, `cell`, and `slide`.
7. Set `permissions.edit`, `permissions.download`, `permissions.print`, `permissions.review`.
8. Sign the complete editor configuration.

- [ ] **Step 5: Add the embedded editor page**

Render the ONLYOFFICE script from:

```html
<script src="@Model.OnlyOfficeApiScriptUrl"></script>
```

and initialize:

```javascript
window.officeEditor = new DocsAPI.DocEditor("office-editor", @Html.Raw(Model.EditorConfigJson));
```

If health status is unavailable, do not render the script; render a service-unavailable message plus the WebSystem original-file download link.

- [ ] **Step 6: Register services and options**

In `Program.cs`, configure:

```csharp
builder.Services.Configure<OfficeStorageOptions>(builder.Configuration.GetSection("OfficeStorage"));
builder.Services.Configure<OnlyOfficeOptions>(builder.Configuration.GetSection("OnlyOffice"));
builder.Services.AddSingleton<OnlyOfficeJwtService>();
builder.Services.AddScoped<OfficeDocumentRepository>();
builder.Services.AddScoped<OfficePermissionService>();
builder.Services.AddScoped<OnlyOfficeEditorService>();
```

- [ ] **Step 7: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter "OnlyOfficeJwtTests|OfficeEditorConfigurationTests"
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 8: Commit checkpoint**

```bash
git add source/WebSystem.csproj source/Services/Office/OnlyOfficeJwtService.cs source/Services/Office/OnlyOfficeEditorService.cs source/Pages/OfficeDocument.cshtml source/Pages/OfficeDocument.cshtml.cs source/Program.cs tests/WebSystem.Tests/OnlyOfficeJwtTests.cs tests/WebSystem.Tests/OfficeEditorConfigurationTests.cs
git commit -m "feat: embed onlyoffice editor with jwt"
```

---

### Task 7: Add Secure File Download and Idempotent Save Callbacks

**Files:**
- Create: `source/Services/Office/OnlyOfficeCallbackService.cs`
- Modify: `source/Program.cs`
- Test: `tests/WebSystem.Tests/OnlyOfficeCallbackTests.cs`

**Interfaces:**
- Consumes: JWT service, repository, storage, permission service, `IHttpClientFactory`, options.
- Produces: `HandleAsync`, `/api/office/documents/{id}/content`, `/api/office/documents/{id}/callback`, `/office/documents/{id}/download`.

- [ ] **Step 1: Write callback-state tests**

Use fake repository/storage/download adapters so the state machine can be tested without SQL Server:

```csharp
[Theory]
[InlineData(1, false, false)]
[InlineData(2, true, true)]
[InlineData(3, false, false)]
[InlineData(4, false, false)]
[InlineData(6, true, true)]
[InlineData(7, false, false)]
public async Task CallbackStatusControlsDownloadAndVersioning(
    int status, bool downloads, bool versions)
{
    var fixture = CallbackFixture.Create(status);
    var result = await fixture.Service.HandleAsync(fixture.Context, CancellationToken.None);

    Assert.Equal(downloads, fixture.Downloader.WasCalled);
    Assert.Equal(versions, fixture.Repository.CompletedJobs == 1);
    Assert.Equal(0, result.Error);
}
```

Add duplicate-callback, invalid-JWT, wrong-key, disallowed-host, failed-download, and atomic-replacement-failure cases.

- [ ] **Step 2: Run tests and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OnlyOfficeCallbackTests
```

Expected: FAIL because the callback service is absent.

- [ ] **Step 3: Implement callback validation and state machine**

Core branch:

```csharp
return request.Status switch
{
    1 or 4 => OnlyOfficeCallbackResult.Success,
    2 => await SaveAsync(context, "session-save", rotateEditorKey: true, ct),
    6 => await SaveAsync(context, "force-save", rotateEditorKey: false, ct),
    3 => await RecordOnlyOfficeErrorAsync(context, "session-save-error", ct),
    7 => await RecordOnlyOfficeErrorAsync(context, "force-save-error", ct),
    _ => await RejectUnknownStatusAsync(context, ct)
};
```

`SaveAsync` must:

- Derive the idempotency key from document ID, EditorKey, status, callback URL hash, and force-save type.
- Insert a save job; if its unique key already exists, return success without another version.
- Require callback URL host and port to match configured `OnlyOffice:InternalUrl`.
- Download with a named `HttpClient` and configured timeout.
- Reject redirects to a different host.
- Enforce `MaxFileBytes`.
- Stage, validate ZIP package structure, atomically commit, complete the save job, and audit.
- Mark the save job failed and keep the current file unchanged on any exception.

- [ ] **Step 4: Map the download endpoints**

```csharp
app.MapGet("/api/office/documents/{id:int}/content", ...);
app.MapPost("/api/office/documents/{id:int}/callback", ...);
app.MapGet("/office/documents/{id:int}/download", [Authorize] ...);
```

The ONLYOFFICE content route validates the purpose, document ID, and version claims from its query token. The user-facing download route checks current Cookie identity and Viewer-or-higher permission.

- [ ] **Step 5: Return the ONLYOFFICE callback contract**

Return:

```csharp
Results.Json(new { error = 0 })
```

only after a successful no-op, completed save, recorded ONLYOFFICE error, or recognized duplicate. Return `{ error = 1 }` for invalid payload, invalid token, failed download, or failed storage commit.

- [ ] **Step 6: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OnlyOfficeCallbackTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 7: Commit checkpoint**

```bash
git add source/Services/Office/OnlyOfficeCallbackService.cs source/Program.cs tests/WebSystem.Tests/OnlyOfficeCallbackTests.cs
git commit -m "feat: save onlyoffice callbacks safely"
```

---

### Task 8: Add Version History, Restore, and PDF Export

**Files:**
- Create: `source/Pages/OfficeVersions.cshtml`
- Create: `source/Pages/OfficeVersions.cshtml.cs`
- Create: `source/Services/Office/OnlyOfficeConversionService.cs`
- Modify: `source/Program.cs`
- Test: `tests/WebSystem.Tests/OfficeVersionTests.cs`
- Test: `tests/WebSystem.Tests/OnlyOfficeConversionTests.cs`

**Interfaces:**
- Consumes: repository, storage, permissions, JWT service, named ONLYOFFICE HttpClient.
- Produces: version list/download/restore handlers and PDF export endpoint.

- [ ] **Step 1: Write failing restore and export tests**

```csharp
[Fact]
public async Task RestoreCreatesANewVersionAndRotatesEditorKey()
{
    var fixture = VersionFixture.Create();
    var before = fixture.Document.EditorKey;
    await fixture.Service.RestoreAsync(42, 2, fixture.Owner, CancellationToken.None);

    Assert.Equal(4, fixture.Repository.CurrentVersion);
    Assert.NotEqual(before, fixture.Repository.EditorKey);
    Assert.Equal("restore", fixture.Repository.LastSaveReason);
}

[Fact]
public async Task PdfCacheIsInvalidatedWhenVersionChanges()
{
    var fixture = ConversionFixture.Create();
    await fixture.Service.ExportPdfAsync(42, 3, CancellationToken.None);
    await fixture.Service.ExportPdfAsync(42, 4, CancellationToken.None);
    Assert.Equal(2, fixture.OnlyOffice.RequestCount);
}
```

- [ ] **Step 2: Run tests and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter "OfficeVersionTests|OnlyOfficeConversionTests"
```

Expected: FAIL because version/convert services are absent.

- [ ] **Step 3: Implement version page and handlers**

Expose:

```csharp
public Task OnGetAsync(int id);
public Task<IActionResult> OnGetDownloadAsync(int id, int versionNo);
public Task<IActionResult> OnPostRestoreAsync(int id, int versionNo);
```

Viewer can list/download. Restore requires Owner-equivalent access, copies the selected version into a staged current file, creates a new `restore` version, rotates EditorKey, and writes audit/notification records.

- [ ] **Step 4: Implement ONLYOFFICE conversion**

Create a conversion request with a JWT, source file URL, input file type, output type `pdf`, unique asynchronous key, and `async=false`. Accept the returned result URL only from the configured ONLYOFFICE host, download to `exports/{documentId}/{version}.pdf`, and stream it to the authorized user.

- [ ] **Step 5: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter "OfficeVersionTests|OnlyOfficeConversionTests"
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 6: Commit checkpoint**

```bash
git add source/Pages/OfficeVersions.cshtml source/Pages/OfficeVersions.cshtml.cs source/Services/Office/OnlyOfficeConversionService.cs source/Program.cs tests/WebSystem.Tests/OfficeVersionTests.cs tests/WebSystem.Tests/OnlyOfficeConversionTests.cs
git commit -m "feat: add office versions and pdf export"
```

---

### Task 9: Add Sharing, Notifications, Audit UI, and Service Health

**Files:**
- Create: `source/Pages/OfficePermissions.cshtml`
- Create: `source/Pages/OfficePermissions.cshtml.cs`
- Create: `source/Services/Office/OnlyOfficeHealthService.cs`
- Modify: `source/Services/WorkspaceService.cs:1593-1676`
- Modify: `source/Services/NotificationLinkResolver.cs`
- Modify: `source/Pages/Notifications.cshtml`
- Modify: `source/Program.cs`
- Test: `tests/WebSystem.Tests/OfficeNotificationTests.cs`
- Test: `tests/WebSystem.Tests/OnlyOfficeHealthTests.cs`

**Interfaces:**
- Consumes: Office permission service, repository audit API, existing Notifications table.
- Produces: sharing UI, Office notification routing, cached health status.

- [ ] **Step 1: Write failing notification and health tests**

```csharp
[Theory]
[InlineData("office_invite_edit")]
[InlineData("office_invite_view")]
[InlineData("office_permission_changed")]
[InlineData("office_version_restored")]
public void OfficeNotificationsLinkToTheDocument(string kind)
{
    var item = NotificationFixture.Create(kind, officeDocumentId: 42);
    Assert.Equal("/OfficeDocument/42", NotificationLinkResolver.Resolve(item));
}

[Fact]
public async Task HealthFailureIsCachedForConfiguredWindow()
{
    var fixture = HealthFixture.Create(failing: true);
    await fixture.Service.GetStatusAsync(CancellationToken.None);
    await fixture.Service.GetStatusAsync(CancellationToken.None);
    Assert.Equal(1, fixture.Handler.RequestCount);
}
```

- [ ] **Step 2: Run tests and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter "OfficeNotificationTests|OnlyOfficeHealthTests"
```

Expected: FAIL because Office notification fields and health service are absent.

- [ ] **Step 3: Add OfficeDocumentId to Notifications**

Add nullable `OfficeDocumentId`, its index and foreign key. Extend `NotificationSummary` and read queries. Insert notifications only when effective access changes, excluding self-notifications.

- [ ] **Step 4: Implement permission management**

Owner/admin page supports active-user search, setting Viewer/Editor, and removing access. It may not remove or downgrade the document Owner. Every change writes an audit row and the appropriate notification.

- [ ] **Step 5: Implement cached health status**

Probe:

```text
{OnlyOffice.InternalUrl}/healthcheck
```

through a named HttpClient. Cache both success and failure for `HealthCheckSeconds`. Never block WebSystem startup on the result.

- [ ] **Step 6: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter "OfficeNotificationTests|OnlyOfficeHealthTests"
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 7: Commit checkpoint**

```bash
git add source/Pages/OfficePermissions.cshtml source/Pages/OfficePermissions.cshtml.cs source/Services/Office/OnlyOfficeHealthService.cs source/Services/WorkspaceService.cs source/Services/NotificationLinkResolver.cs source/Pages/Notifications.cshtml source/Program.cs tests/WebSystem.Tests/OfficeNotificationTests.cs tests/WebSystem.Tests/OnlyOfficeHealthTests.cs
git commit -m "feat: add office sharing notifications and health"
```

---

### Task 10: Add Retention Cleanup and Recovery Compensation

**Files:**
- Create: `source/Services/Office/OfficeCleanupService.cs`
- Modify: `source/Program.cs`
- Test: `tests/WebSystem.Tests/OfficeCleanupTests.cs`

**Interfaces:**
- Consumes: repository, storage, options, logger.
- Produces: hosted cleanup service and `RunOnceAsync`.

- [ ] **Step 1: Write failing cleanup tests**

```csharp
[Fact]
public async Task CleanupDeletesOnlyExpiredDocumentTrash()
{
    var fixture = CleanupFixture.Create(retentionDays: 30);
    fixture.AddTrash(documentId: 1, ageDays: 31);
    fixture.AddTrash(documentId: 2, ageDays: 29);

    await fixture.Service.RunOnceAsync(CancellationToken.None);

    Assert.False(fixture.TrashExists(1));
    Assert.True(fixture.TrashExists(2));
}

[Fact]
public async Task CleanupNeverDeletesOutsideStorageRoot()
{
    var fixture = CleanupFixture.CreateWithEscapingRepositoryPath();
    await Assert.ThrowsAsync<InvalidOperationException>(
        () => fixture.Service.RunOnceAsync(CancellationToken.None));
    Assert.True(fixture.ExternalSentinelExists);
}
```

- [ ] **Step 2: Run tests and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficeCleanupTests
```

Expected: FAIL because cleanup service is absent.

- [ ] **Step 3: Implement cleanup**

The hosted service waits until application startup completes, runs once per day, and:

- Permanently deletes only records soft-deleted longer than 30 days.
- Deletes temp callback files older than 24 hours.
- Marks Pending save jobs older than 30 minutes as Failed after checking no completed file exists.
- Removes cached exports for non-current versions beyond retention policy.
- Keeps the latest 100 completed versions per document.
- Resolves every target through `OfficeStorageService.ResolveRelativePath`.

- [ ] **Step 4: Register the hosted service**

```csharp
builder.Services.AddHostedService<OfficeCleanupService>();
```

Cleanup exceptions are logged and must not stop the host.

- [ ] **Step 5: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OfficeCleanupTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 6: Commit checkpoint**

```bash
git add source/Services/Office/OfficeCleanupService.cs source/Program.cs tests/WebSystem.Tests/OfficeCleanupTests.cs
git commit -m "feat: add office retention cleanup"
```

---

### Task 11: Remove the Legacy Luckysheet Feature and Schema

**Files:**
- Delete: `source/Pages/Documents.cshtml`
- Delete: `source/Pages/Documents.cshtml.cs`
- Delete: `source/Pages/Document.cshtml`
- Delete: `source/Pages/Document.cshtml.cs`
- Delete: `source/Hubs/DocumentHub.cs`
- Modify: `source/Program.cs`
- Modify: `source/Services/WorkspaceService.cs`
- Modify: `source/Services/AdminService.cs`
- Modify: `source/Pages/Admin.cshtml`
- Modify: `source/Pages/Admin.cshtml.cs`
- Modify: `source/wwwroot/js/site.js`
- Modify: `source/wwwroot/css/site.css`
- Delete: `source/wwwroot/lib/luckysheet/`
- Delete: `source/wwwroot/lib/signalr/` only if no remaining feature uses SignalR
- Modify: `source/Data/DbInitializer.cs`
- Modify: `database/04_ReplaceLegacyDocumentsWithOfficeCenter.sql`
- Delete: legacy spreadsheet-specific tests
- Test: `tests/WebSystem.Tests/LegacySpreadsheetRemovalTests.cs`

**Interfaces:**
- Consumes: completed Office document center.
- Produces: a source tree with no legacy document pages, routes, services, assets, schema, or notification kinds.

- [ ] **Step 1: Write the failing removal test before deleting code**

```csharp
[Fact]
public void LegacySpreadsheetFeatureIsAbsent()
{
    var root = RepoRoot();
    Assert.False(File.Exists(Path.Combine(root, "source", "Pages", "Documents.cshtml")));
    Assert.False(File.Exists(Path.Combine(root, "source", "Pages", "Document.cshtml")));
    Assert.False(Directory.Exists(Path.Combine(root, "source", "wwwroot", "lib", "luckysheet")));

    var program = File.ReadAllText(Path.Combine(root, "source", "Program.cs"));
    var workspace = File.ReadAllText(Path.Combine(root, "source", "Services", "WorkspaceService.cs"));
    var schema = File.ReadAllText(Path.Combine(root, "source", "Data", "DbInitializer.cs"));

    Assert.DoesNotContain("/api/documents/", program);
    Assert.DoesNotContain("/ws/documents/", program);
    Assert.DoesNotContain("TableSocketHub", program);
    Assert.DoesNotContain("SaveWorkbookJsonAsync", workspace);
    Assert.DoesNotContain("DocumentMentions", schema);
}
```

- [ ] **Step 2: Run the removal test and verify it fails**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter LegacySpreadsheetRemovalTests
```

Expected: FAIL because legacy files and symbols still exist.

- [ ] **Step 3: Delete legacy pages, Hub, routes, DTOs, export, and assets**

Remove:

```text
/api/documents/*
/documents/{id}/export
/ws/documents/*
CellUpdate
WorkbookSaveRequest
DocumentRenameRequest
TableSocketHub
DocumentHub
```

Remove `AddSignalR` and `MapHub` only if no non-Office feature uses SignalR after this task.

- [ ] **Step 4: Remove legacy service and admin methods**

Delete all document/workbook/cell/mention/spreadsheet-export methods and records from `WorkspaceService`, and legacy document permission methods from `AdminService` and Admin pages. Keep forum, announcements, attachments, likes, polls, comments, and notifications intact.

- [ ] **Step 5: Remove old notification and database fields**

Delete `document_invite` and `document_mention` branches. In the upgrade SQL:

1. Delete notifications with legacy `DocumentId`.
2. Drop `FK_Notifications_Documents` if present.
3. Drop legacy `Notifications.DocumentId`.
4. Drop `DocumentMentions`, `DocumentCells`, `DocumentPermissions`, `Documents` in dependency order.

Use `sys.foreign_keys` and `COL_LENGTH` guards so the script is idempotent.

- [ ] **Step 6: Remove obsolete tests and update retained tests**

Delete:

```text
tests/WebSystem.Tests/DocumentSignalRAndMentionTests.cs
tests/WebSystem.Tests/SpreadsheetExportTests.cs
tests/WebSystem.Tests/SpreadsheetLayoutMarkupTests.cs
```

Update any route or navigation assertion to use `/OfficeDocuments`.

- [ ] **Step 7: Run removal and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter LegacySpreadsheetRemovalTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 8: Commit checkpoint**

```bash
git add -A
git commit -m "refactor: remove legacy online spreadsheets"
```

---

### Task 12: Add Offline Deployment, Diagnostics, and Backup Documentation

**Files:**
- Create: `tools/docker-compose.onlyoffice.yml`
- Create: `tools/Test-OnlyOfficeConnection.ps1`
- Modify: `appsettings.Production.template.json`
- Modify: `README_OfflineDeploy.md`
- Modify: `source/deployment/README_OfflineDeploy.md`
- Modify: `source/deployment/appsettings.Production.template.json`
- Test: `tests/WebSystem.Tests/OnlyOfficeDeploymentTests.cs`

**Interfaces:**
- Consumes: all application configuration names from Task 1.
- Produces: reproducible intranet deployment and a read-only connectivity diagnostic.

- [ ] **Step 1: Write failing deployment contract tests**

```csharp
[Fact]
public void DeploymentFilesContainRequiredOnlyOfficeSettings()
{
    var compose = ReadRepoFile("tools", "docker-compose.onlyoffice.yml");
    var template = ReadRepoFile("appsettings.Production.template.json");
    var readme = ReadRepoFile("README_OfflineDeploy.md");

    Assert.Contains("onlyoffice/documentserver", compose);
    Assert.Contains("JWT_ENABLED", compose);
    Assert.Contains("JWT_SECRET", compose);
    Assert.Contains("\"OnlyOffice\"", template);
    Assert.Contains("\"OfficeStorage\"", template);
    Assert.Contains("office.internal", readme);
    Assert.Contains("备份", readme);
    Assert.Contains("恢复", readme);
}
```

- [ ] **Step 2: Run tests and verify failure**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OnlyOfficeDeploymentTests
```

Expected: FAIL because deployment files are absent.

- [ ] **Step 3: Add the ONLYOFFICE Compose template**

Use:

```yaml
services:
  onlyoffice:
    image: onlyoffice/documentserver:9.4.0
    restart: unless-stopped
    environment:
      JWT_ENABLED: "true"
      JWT_SECRET: "${ONLYOFFICE_JWT_SECRET}"
    ports:
      - "127.0.0.1:8080:80"
    volumes:
      - onlyoffice_data:/var/www/onlyoffice/Data
      - onlyoffice_logs:/var/log/onlyoffice
      - onlyoffice_lib:/var/lib/onlyoffice
      - onlyoffice_db:/var/lib/postgresql

volumes:
  onlyoffice_data:
  onlyoffice_logs:
  onlyoffice_lib:
  onlyoffice_db:
```

Terminate TLS at the documented Nginx reverse proxy; do not expose port 8080 to the wider intranet.

- [ ] **Step 4: Add read-only diagnostics**

`Test-OnlyOfficeConnection.ps1` accepts WebSystem URL and ONLYOFFICE URL, checks HTTPS, `/healthcheck`, DNS resolution, and reports whether each server can reach the other. It must not create, upload, edit, or delete files.

- [ ] **Step 5: Update deployment and recovery docs**

Document:

- Linux/Docker installation.
- Internal DNS and certificates.
- Generating a 32-byte-or-longer JWT secret.
- Placing the same secret in Docker and WebSystem configuration.
- NTFS permissions for `D:\WebSystemData\office`.
- Firewall rules.
- SQL plus file-store coordinated backup.
- Restore ordering: storage, SQL, WebSystem, ONLYOFFICE.
- Health diagnostics and log locations.
- Upgrade procedure and rollback to the previous ONLYOFFICE image.

- [ ] **Step 6: Run focused and full tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --filter OnlyOfficeDeploymentTests
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release
```

Expected: PASS with zero failures.

- [ ] **Step 7: Commit checkpoint**

```bash
git add tools/docker-compose.onlyoffice.yml tools/Test-OnlyOfficeConnection.ps1 appsettings.Production.template.json README_OfflineDeploy.md source/deployment tests/WebSystem.Tests/OnlyOfficeDeploymentTests.cs
git commit -m "docs: add onlyoffice offline deployment"
```

---

### Task 13: Full Verification and Release Package

**Files:**
- Modify only files required by failures discovered during this task.
- Regenerate: `publish/`

**Interfaces:**
- Consumes: all previous tasks.
- Produces: verified source, self-contained Windows publish output, deployment instructions, and a manually validated ONLYOFFICE integration.

- [ ] **Step 1: Run all automated tests**

```powershell
dotnet test tests\WebSystem.Tests\WebSystem.Tests.csproj -c Release --no-restore
```

Expected: zero failed and zero skipped tests.

- [ ] **Step 2: Build Release**

```powershell
dotnet build source\WebSystem.csproj -c Release --no-restore
```

Expected: exit code 0, zero warnings, zero errors.

- [ ] **Step 3: Publish to a fresh staging directory**

```powershell
dotnet publish source\WebSystem.csproj -c Release -r win-x64 --self-contained true -o publish-staging
```

Expected: `publish-staging\WebSystem.exe`, Office templates, configuration, and no Luckysheet assets.

- [ ] **Step 4: Run the source/removal audit**

```powershell
rg -n "Luckysheet|luckysheet|DocumentHub|TableSocketHub|SaveWorkbookJsonAsync|DocumentMentions|/api/documents/|/ws/documents/" source tests database
```

Expected: no legacy production references; only historical design documents may mention the removed feature.

- [ ] **Step 5: Run the two-user browser acceptance**

Using two accounts in separate browser profiles:

1. Create one DOCX, one XLSX, and one PPTX.
2. Grant the second account Editor access.
3. Open the same file from both accounts.
4. Confirm both appear in one collaboration session.
5. Edit from each account and confirm changes appear remotely.
6. Close both editors and wait at least the configured save delay.
7. Reopen and confirm persisted content.
8. Confirm a new completed version exists.
9. Restore a prior version and verify a new version plus a new EditorKey.
10. Export PDF and open the result.

- [ ] **Step 6: Run failure-mode acceptance**

1. Stop ONLYOFFICE.
2. Confirm forum, notification, login, document list, version list, and original download still work.
3. Confirm edit page shows the offline message.
4. Restart ONLYOFFICE.
5. Simulate status 3 and 7 callbacks in the integration test harness.
6. Confirm current files are unchanged and failed save jobs/audit rows exist.

- [ ] **Step 7: Validate backup and restore**

Back up SQL Server and the Office storage root in one maintenance window, restore to an isolated test machine, and verify document metadata, current files, versions, permissions, and editor opening.

- [ ] **Step 8: Replace the release package only after verification**

Compare `publish-staging` with `publish`, preserve the production configuration template, then replace the package through the project’s release procedure. Do not overwrite a live server from the development workspace.

- [ ] **Step 9: Final commit checkpoint**

```bash
git add -A
git commit -m "feat: replace online spreadsheets with onlyoffice document center"
```

---

## Plan Self-Review Results

- Every design section has a corresponding implementation task.
- All legacy spreadsheet files, routes, services, assets, notifications, tests, and tables are removed in Task 11.
- JWT, download authorization, callback status handling, idempotency, SSRF prevention, file limits, atomic replacement, versioning, restore, PDF conversion, and service degradation have explicit tasks and tests.
- `EditorKey` remains stable for status 6 force saves and rotates only after status 2 completed-session saves or version restore.
- Failed save jobs do not create completed versions or advance `CurrentVersion`.
- No task requires anonymous links, SSO, macros, old-table migration, or document-body search.
- The plan contains no deferred implementation placeholders.
