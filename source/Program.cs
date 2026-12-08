using System.Net.WebSockets;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.StaticFiles;
using WebSystem.Data;
using WebSystem.Hubs;
using WebSystem.Services;

var builder = WebApplication.CreateBuilder(args);
var uploadOptions = builder.Configuration.GetSection("UploadLimits").Get<UploadOptions>() ?? new UploadOptions();

// 配置 Kestrel 与大文件上传大小限制、Razor Pages、Cookie 认证及 SignalR
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = uploadOptions.MaxRequestBodyBytes;
});
builder.Services.AddRazorPages();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.AccessDeniedPath = "/Login";
        options.Cookie.Name = "WebSystem.Auth";
    });
builder.Services.AddAuthorization();
builder.Services.AddSignalR();
// 注册核心业务服务与实时通信集线器
builder.Services.AddSingleton<AppDb>();
builder.Services.AddSingleton<PasswordHasher>();
builder.Services.AddScoped<DbInitializer>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<WorkspaceService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<ChunkUploadService>();
builder.Services.AddScoped<ChatService>();
builder.Services.AddScoped<QuizService>();
builder.Services.AddSingleton<TableSocketHub>();
builder.Services.AddSingleton<OnlinePresenceService>();
builder.Services.Configure<UploadOptions>(builder.Configuration.GetSection("UploadLimits"));
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = uploadOptions.MaxRequestBodyBytes;
    options.ValueLengthLimit = int.MaxValue;
    options.MultipartHeadersLengthLimit = 64 * 1024;
});
builder.Services.Configure<IISServerOptions>(options =>
{
    options.MaxRequestBodySize = uploadOptions.MaxRequestBodyBytes;
});

var app = builder.Build();
var enableHttpsRedirection = app.Configuration.GetValue("EnableHttpsRedirection", false);

// 应用启动时初始化数据库结构及默认管理员账号
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<DbInitializer>().InitializeAsync();
}

// 配置 HTTP 请求管道与异常处理
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // 生产环境如需启用 HSTS，默认保留时长为 30 天
    if (enableHttpsRedirection)
    {
        app.UseHsts();
    }
}

if (enableHttpsRedirection)
{
    app.UseHttpsRedirection();
}
// 补充常见办公文档与图片扩展名的静态资源 MIME 映射
var contentTypeProvider = new FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".7z"] = "application/x-7z-compressed";
contentTypeProvider.Mappings[".rar"] = "application/vnd.rar";
contentTypeProvider.Mappings[".doc"] = "application/msword";
contentTypeProvider.Mappings[".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
contentTypeProvider.Mappings[".xls"] = "application/vnd.ms-excel";
contentTypeProvider.Mappings[".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
contentTypeProvider.Mappings[".xlsm"] = "application/vnd.ms-excel.sheet.macroEnabled.12";
contentTypeProvider.Mappings[".ppt"] = "application/vnd.ms-powerpoint";
contentTypeProvider.Mappings[".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation";
contentTypeProvider.Mappings[".tif"] = "image/tiff";
contentTypeProvider.Mappings[".tiff"] = "image/tiff";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypeProvider });

app.UseRouting();

app.UseAuthentication();
app.Use(async (context, next) =>
{
    var user = context.User.ToCurrentUser();
    if (user is not null)
    {
        context.RequestServices.GetRequiredService<OnlinePresenceService>().Touch(user);
    }

    await next();
});
app.UseAuthorization();
app.UseWebSockets();

// 映射 Razor Pages、SignalR 集线器及在线成员心跳接口
app.MapRazorPages();
app.MapHub<DocumentHub>("/hubs/documents");
app.MapHub<ChatHub>("/hubs/chat");
app.MapPost("/api/presence/heartbeat", [Authorize] (HttpContext http, OnlinePresenceService presence) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null)
    {
        return Results.Forbid();
    }

    presence.Touch(user);
    var users = presence.GetOnlineUsers(user.Id)
        .Select(item => new
        {
            item.Id,
            item.UserName,
            item.DisplayName,
            item.Initial,
            item.AvatarHue,
            item.IsCurrentUser
        })
        .ToList();

    return Results.Json(new { count = users.Count, users });
});
// 大文件分片上传会话接口（初始化、上传分片、合并完成）
app.MapPost("/api/uploads/sessions", [Authorize] async (UploadSessionRequest request, HttpContext http, ChunkUploadService uploads) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null)
    {
        return Results.Forbid();
    }

    try
    {
        var session = await uploads.StartAsync(request, user, http.RequestAborted);
        return Results.Json(session);
    }
    catch (UploadValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});
app.MapPut("/api/uploads/{uploadId}/chunks/{chunkIndex:int}", [Authorize] async (string uploadId, int chunkIndex, HttpContext http, ChunkUploadService uploads) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null)
    {
        return Results.Forbid();
    }

    try
    {
        await uploads.SaveChunkAsync(uploadId, chunkIndex, http.Request.Body, user, http.RequestAborted);
        return Results.Ok();
    }
    catch (UploadValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});
app.MapPost("/api/uploads/{uploadId}/complete", [Authorize] async (string uploadId, HttpContext http, ChunkUploadService uploads) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null)
    {
        return Results.Forbid();
    }

    try
    {
        var session = await uploads.CompleteAsync(uploadId, user, http.RequestAborted);
        return Results.Json(session);
    }
    catch (UploadValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});
// 在线表格数据读写、@提及查询与协同保存接口
app.MapGet("/api/documents/{id:int}/cells", [Authorize] async (int id, WorkspaceService service) => Results.Json(await service.GetCellsAsync(id)));
app.MapGet("/api/documents/{id:int}/mention-users", [Authorize] async (int id, HttpContext http, WorkspaceService service) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null || !await service.DocumentExistsAsync(id))
    {
        return Results.Forbid();
    }

    return Results.Json(await service.GetMentionableUsersAsync(user));
});
app.MapGet("/api/documents/{id:int}/mentions", [Authorize] async (int id, HttpContext http, WorkspaceService service) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null || !await service.DocumentExistsAsync(id))
    {
        return Results.Forbid();
    }

    return Results.Json(await service.GetDocumentMentionsAsync(id));
});
app.MapGet("/api/documents/{id:int}/workbook", [Authorize] async (int id, WorkspaceService service) =>
{
    var json = await service.GetWorkbookJsonAsync(id);
    return Results.Text(json ?? "null", "application/json", Encoding.UTF8);
});
app.MapPost("/api/documents/{id:int}/workbook", [Authorize] async (int id, WorkbookSaveRequest request, HttpContext http, WorkspaceService service, IHubContext<DocumentHub> hubContext) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null || !await service.CanEditDocumentAsync(id, user))
    {
        return Results.Forbid();
    }

    await service.SaveWorkbookJsonAsync(id, request.ContentJson ?? "[]", user, request.Mentions ?? []);
    await hubContext.Clients.Group(DocumentHub.GroupName(id)).SendAsync("ReceiveWorkbookSaved", new
    {
        documentId = id,
        actorId = user.Id,
        userName = user.UserName,
        displayName = user.DisplayName,
        avatarHue = user.AvatarHue,
        at = DateTimeOffset.UtcNow
    });
    return Results.Ok();
});
app.MapPost("/api/documents/{id:int}/title", [Authorize] async (int id, DocumentRenameRequest request, HttpContext http, WorkspaceService service, IHubContext<DocumentHub> hubContext) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null || !await service.CanEditDocumentAsync(id, user))
    {
        return Results.Forbid();
    }

    var title = request.Title?.Trim();
    if (string.IsNullOrWhiteSpace(title))
    {
        return Results.BadRequest(new { message = "表格名称不能为空" });
    }

    if (title.Length > 160)
    {
        return Results.BadRequest(new { message = "表格名称不能超过 160 个字符" });
    }

    if (!await service.RenameDocumentAsync(id, title))
    {
        return Results.NotFound();
    }

    await hubContext.Clients.Group(DocumentHub.GroupName(id)).SendAsync("ReceiveDocumentRenamed", new
    {
        documentId = id,
        title,
        actorId = user.Id,
        userName = user.UserName,
        displayName = user.DisplayName,
        at = DateTimeOffset.UtcNow
    });
    return Results.Json(new { title });
});
app.MapPost("/api/documents/{id:int}/cells", [Authorize] async (int id, CellUpdate update, HttpContext http, WorkspaceService service, TableSocketHub sockets) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null || !await service.CanEditDocumentAsync(id, user))
    {
        return Results.Forbid();
    }

    await service.SaveCellAsync(id, update.RowNo, update.ColNo, update.Value ?? "", user);
    await sockets.BroadcastAsync(id, JsonSerializer.Serialize(update));
    return Results.Ok();
});
// 表格导出、附件下载与图片打包下载接口
app.MapGet("/documents/{id:int}/export", [Authorize] async (int id, WorkspaceService service) =>
{
    var title = await service.GetDocumentTitleAsync(id);
    if (title is null)
    {
        return Results.NotFound();
    }

    var bytes = await service.ExportSpreadsheetXmlAsync(id);
    return Results.File(bytes, "application/vnd.ms-excel", $"{SanitizeDownloadFileName(title)}.xls");
});
app.MapGet("/attachments/{id:int}/download", [Authorize] async (int id, WorkspaceService service, IWebHostEnvironment environment) =>
{
    var attachment = await service.GetPostAttachmentAsync(id);
    if (attachment is null)
    {
        return Results.NotFound();
    }

    var uploadsRoot = Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"));
    var relativePath = attachment.StoredPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
    var filePath = Path.GetFullPath(Path.Combine(environment.WebRootPath, relativePath));
    if (!filePath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
    {
        return Results.NotFound();
    }

    var contentType = string.IsNullOrWhiteSpace(attachment.ContentType)
        ? "application/octet-stream"
        : attachment.ContentType;
    return Results.File(File.OpenRead(filePath), contentType, attachment.FileName, enableRangeProcessing: true);
});
app.MapGet("/comment-attachments/{id:int}/download", [Authorize] async (int id, WorkspaceService service, IWebHostEnvironment environment) =>
{
    var attachment = await service.GetCommentAttachmentAsync(id);
    if (attachment is null)
    {
        return Results.NotFound();
    }

    var uploadsRoot = Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"));
    var relativePath = attachment.StoredPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
    var filePath = Path.GetFullPath(Path.Combine(environment.WebRootPath, relativePath));
    if (!filePath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
    {
        return Results.NotFound();
    }

    var contentType = string.IsNullOrWhiteSpace(attachment.ContentType)
        ? "application/octet-stream"
        : attachment.ContentType;
    return Results.File(File.OpenRead(filePath), contentType, attachment.FileName, enableRangeProcessing: true);
});
app.MapGet("/announcement-attachments/{id:int}/download", [Authorize] async (int id, AdminService service, IWebHostEnvironment environment) =>
{
    var attachment = await service.GetAnnouncementAttachmentAsync(id);
    if (attachment is null)
    {
        return Results.NotFound();
    }

    var uploadsRoot = Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"));
    var relativePath = attachment.StoredPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
    var filePath = Path.GetFullPath(Path.Combine(environment.WebRootPath, relativePath));
    if (!filePath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
    {
        return Results.NotFound();
    }

    var contentType = string.IsNullOrWhiteSpace(attachment.ContentType)
        ? "application/octet-stream"
        : attachment.ContentType;
    return Results.File(File.OpenRead(filePath), contentType, attachment.FileName, enableRangeProcessing: true);
});
app.MapGet("/posts/{id:int}/images.zip", [Authorize] async (int id, WorkspaceService service, IWebHostEnvironment environment, HttpContext http) =>
{
    var attachments = (await service.GetPostImageAttachmentsAsync(id))
        .Select(attachment => new ZipAttachmentItem(attachment.FileName, attachment.StoredPath))
        .ToList();
    return await CreateAttachmentZipAsync(attachments, environment, http, $"post-{id}-images.zip");
});
app.MapGet("/comments/{id:int}/images.zip", [Authorize] async (int id, WorkspaceService service, IWebHostEnvironment environment, HttpContext http) =>
{
    var attachments = (await service.GetCommentImageAttachmentsAsync(id))
        .Select(attachment => new ZipAttachmentItem(attachment.FileName, attachment.StoredPath))
        .ToList();
    return await CreateAttachmentZipAsync(attachments, environment, http, $"comment-{id}-images.zip");
});
app.MapGet("/announcements/{id:int}/images.zip", [Authorize] async (int id, AdminService service, IWebHostEnvironment environment, HttpContext http) =>
{
    var attachments = (await service.GetAnnouncementImageAttachmentsAsync(id))
        .Select(attachment => new ZipAttachmentItem(attachment.FileName, attachment.StoredPath))
        .ToList();
    return await CreateAttachmentZipAsync(attachments, environment, http, $"announcement-{id}-images.zip");
});
app.Map("/ws/documents/{id:int}", async (int id, HttpContext context, TableSocketHub sockets) =>
{
    if (context.User.Identity?.IsAuthenticated != true)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }

    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    await sockets.AttachAsync(id, socket);
});

// 即时聊天接口：未读统计、联系人、会话与群成员管理、消息收发、撤回、已读与搜索
app.MapGet("/api/chat/unread-count", [Authorize] async (HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    return Results.Json(new { count = await chat.GetTotalUnreadCountAsync(user.Id) });
});

app.MapGet("/api/chat/contacts", [Authorize] async (HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    return Results.Json(await chat.GetContactsAsync(user));
});

app.MapGet("/api/chat/users/{userId:int}/card", [Authorize] async (int userId, int? conversationId, HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        return Results.Json(await chat.GetUserCardAsync(user, userId, conversationId));
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapGet("/api/chat/conversations", [Authorize] async (HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    return Results.Json(await chat.GetConversationsAsync(user));
});

app.MapPost("/api/chat/conversations/direct", [Authorize] async (DirectChatRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var conversation = await chat.EnsureDirectConversationAsync(user, request.TargetUserId);
        await hub.Clients.Users([user.Id.ToString(), request.TargetUserId.ToString()])
            .SendAsync("ReceiveConversationUpdated", new { conversationId = conversation.Id });
        return Results.Json(conversation);
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/group", [Authorize] async (CreateGroupRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var (conversation, memberIds) = await chat.CreateGroupConversationAsync(user, request.Title, request.MemberUserIds ?? []);
        await hub.Clients.Users(memberIds.Select(id => id.ToString()).ToList())
            .SendAsync("ReceiveConversationUpdated", new { conversationId = conversation.Id });
        return Results.Json(conversation);
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapGet("/api/chat/conversations/{id:int}/members", [Authorize] async (int id, HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        return Results.Json(await chat.GetMembersAsync(user, id));
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/rename", [Authorize] async (int id, RenameGroupRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var memberIds = await chat.RenameGroupAsync(user, id, request.Title);
        await hub.Clients.Users(memberIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveConversationUpdated", new { conversationId = id });
        return Results.Ok();
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/members", [Authorize] async (int id, AddGroupMembersRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var memberIds = await chat.AddGroupMembersAsync(user, id, request.UserIds ?? []);
        await hub.Clients.Users(memberIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveConversationUpdated", new { conversationId = id });
        return Results.Ok();
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapDelete("/api/chat/conversations/{id:int}/members/{memberId:int}", [Authorize] async (int id, int memberId, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var affectedIds = await chat.RemoveGroupMemberAsync(user, id, memberId);
        await hub.Clients.Users(affectedIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveConversationUpdated", new { conversationId = id, removedUserId = memberId });
        var unread = await chat.GetTotalUnreadCountAsync(memberId);
        await hub.Clients.User(memberId.ToString()).SendAsync("ReceiveUnreadTotal", unread);
        return Results.Ok();
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/members/remove-batch", [Authorize] async (int id, BatchRemoveGroupMembersRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var (affectedIds, removedIds) = await chat.RemoveGroupMembersBatchAsync(user, id, request.UserIds ?? []);
        await hub.Clients.Users(affectedIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveConversationUpdated", new { conversationId = id, removedUserIds = removedIds });
        foreach (var removedId in removedIds)
        {
            var unread = await chat.GetTotalUnreadCountAsync(removedId);
            await hub.Clients.User(removedId.ToString()).SendAsync("ReceiveUnreadTotal", unread);
        }

        return Results.Ok(new { removedCount = removedIds.Count });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/transfer-owner", [Authorize] async (int id, TransferGroupOwnerRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var memberIds = await chat.TransferGroupOwnerAsync(user, id, request.NewOwnerUserId);
        await hub.Clients.Users(memberIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveConversationUpdated", new { conversationId = id, newOwnerUserId = request.NewOwnerUserId });
        return Results.Ok();
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapDelete("/api/chat/conversations/{id:int}", [Authorize] async (int id, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var (affectedIds, groupTitle) = await chat.DissolveGroupAsync(user, id);
        await hub.Clients.Users(affectedIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveGroupDissolved", new { conversationId = id, title = groupTitle, operatorName = user.DisplayName });
        foreach (var memberId in affectedIds)
        {
            var unread = await chat.GetTotalUnreadCountAsync(memberId);
            await hub.Clients.User(memberId.ToString()).SendAsync("ReceiveUnreadTotal", unread);
        }

        return Results.Ok();
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/pin", [Authorize] async (int id, ToggleConversationFlagRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        await chat.SetPinnedAsync(user, id, request.Enabled);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveConversationUpdated", new { conversationId = id });
        return Results.Ok();
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/mute", [Authorize] async (int id, ToggleConversationFlagRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        await chat.SetMutedAsync(user, id, request.Enabled);
        var unreadTotal = await chat.GetTotalUnreadCountAsync(user.Id);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveUnreadTotal", unreadTotal);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveConversationUpdated", new { conversationId = id });
        return Results.Json(new { unreadTotal });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/unread", [Authorize] async (int id, ToggleConversationFlagRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        await chat.SetManualUnreadAsync(user, id, request.Enabled);
        var unreadTotal = await chat.GetTotalUnreadCountAsync(user.Id);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveUnreadTotal", unreadTotal);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveConversationUpdated", new { conversationId = id });
        return Results.Json(new { unreadTotal });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/hide", [Authorize] async (int id, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        await chat.HideConversationAsync(user, id);
        var unreadTotal = await chat.GetTotalUnreadCountAsync(user.Id);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveUnreadTotal", unreadTotal);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveConversationUpdated", new { conversationId = id });
        return Results.Json(new { unreadTotal });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/mentions/read", [Authorize] async (int id, MarkMentionReadRequest? request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        await chat.MarkMentionsReadAsync(user, id, request?.MessageId);
        var unreadTotal = await chat.GetTotalUnreadCountAsync(user.Id);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveUnreadTotal", unreadTotal);
        return Results.Json(new { unreadTotal });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapGet("/api/chat/conversations/{id:int}/messages", [Authorize] async (int id, long? beforeId, long? afterId, long? aroundId, int? take, HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        return Results.Json(await chat.GetMessagesAsync(user, id, beforeId, afterId, aroundId, take ?? 40));
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapGet("/api/chat/conversations/{id:int}/messages/{messageId:long}/readers", [Authorize] async (int id, long messageId, HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        return Results.Json(await chat.GetMessageReadStatusAsync(user, id, messageId));
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/messages", [Authorize] async (int id, SendChatMessageRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var result = await chat.SendMessageAsync(
            user,
            id,
            request.MessageType,
            request.Content,
            request.CodeContent,
            request.CodeLanguage,
            request.ReplyToMessageId,
            request.UploadId,
            request.ImageUploadIds,
            request.FileUploadIds,
            request.MentionedUserIds,
            request.IsMentionAll ?? false,
            http.RequestAborted);
        var userIds = result.MemberUserIds.Select(uid => uid.ToString()).ToList();
        await hub.Clients.Users(userIds).SendAsync("ReceiveMessage", result.Message);

        if (result.MentionAlert is not null && result.MentionedUserIds.Count > 0)
        {
            var mentionTargets = result.MentionedUserIds.Select(uid => uid.ToString()).ToList();
            await hub.Clients.Users(mentionTargets).SendAsync("ReceiveMention", result.MentionAlert);
        }

        foreach (var memberId in result.MemberUserIds)
        {
            if (memberId == user.Id) continue;
            var unread = await chat.GetTotalUnreadCountAsync(memberId);
            await hub.Clients.User(memberId.ToString()).SendAsync("ReceiveUnreadTotal", unread);
        }

        return Results.Json(result.Message);
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
    catch (UploadValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/read", [Authorize] async (int id, MarkChatReadRequest? request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var receipt = await chat.MarkReadAsync(user, id, request?.UpToMessageId, request?.ClearMentions ?? false);
        await hub.Clients.Users(receipt.MemberUserIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveReadReceipt", new
            {
                conversationId = receipt.ConversationId,
                userId = receipt.UserId,
                lastReadMessageId = receipt.LastReadMessageId
            });
        var unreadTotal = await chat.GetTotalUnreadCountAsync(user.Id);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveUnreadTotal", unreadTotal);
        return Results.Json(new { unreadTotal, lastReadMessageId = receipt.LastReadMessageId });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/messages/{id:long}/recall", [Authorize] async (long id, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var recall = await chat.RecallMessageAsync(user, id);
        await hub.Clients.Users(recall.MemberUserIds.Select(uid => uid.ToString()).ToList())
            .SendAsync("ReceiveMessageRecalled", new
            {
                conversationId = recall.ConversationId,
                messageId = recall.MessageId,
                senderId = recall.SenderId,
                senderName = recall.SenderName
            });
        foreach (var memberId in recall.MemberUserIds)
        {
            var unread = await chat.GetTotalUnreadCountAsync(memberId);
            await hub.Clients.User(memberId.ToString()).SendAsync("ReceiveUnreadTotal", unread);
        }

        return Results.Json(new { recalledText = recall.RecalledText });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapDelete("/api/chat/messages/{id:long}", [Authorize] async (long id, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var conversationId = await chat.DeleteMessageForUserAsync(user, id);
        var unreadTotal = await chat.GetTotalUnreadCountAsync(user.Id);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveUnreadTotal", unreadTotal);
        return Results.Json(new { conversationId, unreadTotal });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/conversations/{id:int}/messages/delete-batch", [Authorize] async (int id, BatchDeleteChatMessagesRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var deletedCount = await chat.DeleteMessagesBatchForUserAsync(user, id, request.MessageIds ?? []);
        var unreadTotal = await chat.GetTotalUnreadCountAsync(user.Id);
        await hub.Clients.User(user.Id.ToString()).SendAsync("ReceiveUnreadTotal", unreadTotal);
        return Results.Json(new { conversationId = id, deletedCount, unreadTotal });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapPost("/api/chat/messages/forward", [Authorize] async (ForwardChatMessagesRequest request, HttpContext http, ChatService chat, IHubContext<ChatHub> hub) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        var targetResults = await chat.ForwardMessagesAsync(
            user,
            request.SourceConversationId,
            request.MessageIds ?? [],
            request.Mode,
            request.TargetConversationIds,
            request.TargetUserIds,
            request.Comment,
            http.RequestAborted);

        var notifiedMemberIds = new HashSet<int>();
        foreach (var target in targetResults)
        {
            var userIdStrings = target.MemberUserIds.Select(uid => uid.ToString()).ToList();
            foreach (var msg in target.Messages)
            {
                await hub.Clients.Users(userIdStrings).SendAsync("ReceiveMessage", msg);
            }

            foreach (var memberId in target.MemberUserIds)
            {
                if (memberId != user.Id)
                {
                    notifiedMemberIds.Add(memberId);
                }
            }
        }

        foreach (var memberId in notifiedMemberIds)
        {
            var unread = await chat.GetTotalUnreadCountAsync(memberId);
            await hub.Clients.User(memberId.ToString()).SendAsync("ReceiveUnreadTotal", unread);
        }

        return Results.Json(new
        {
            targetCount = targetResults.Count,
            targets = targetResults.Select(t => new { conversationId = t.ConversationId, messages = t.Messages })
        });
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapGet("/api/chat/forward-bundles/{bundleId:long}", [Authorize] async (long bundleId, HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        return Results.Json(await chat.GetForwardBundleDetailAsync(user, bundleId));
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapGet("/api/chat/search", [Authorize] async (string? q, int? conversationId, HttpContext http, ChatService chat) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();
    try
    {
        return Results.Json(await chat.SearchMessagesAsync(user, q, conversationId));
    }
    catch (ChatValidationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

app.MapGet("/chat-attachments/{id:int}/download", [Authorize] async (int id, int? inline, HttpContext http, ChatService chat, IWebHostEnvironment environment) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();

    var attachment = await chat.GetAttachmentForDownloadAsync(user, id);
    if (attachment is null)
    {
        return Results.NotFound();
    }

    var uploadsRoot = Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"));
    var relativePath = attachment.StoredPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
    var filePath = Path.GetFullPath(Path.Combine(environment.WebRootPath, relativePath));
    if (!filePath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
    {
        return Results.NotFound();
    }

    var contentType = string.IsNullOrWhiteSpace(attachment.ContentType)
        ? "application/octet-stream"
        : attachment.ContentType;
    if (inline == 1 && string.Equals(attachment.DisplayKind, "image", StringComparison.OrdinalIgnoreCase))
    {
        return Results.File(File.OpenRead(filePath), contentType, enableRangeProcessing: true);
    }

    return Results.File(File.OpenRead(filePath), contentType, attachment.FileName, enableRangeProcessing: true);
});

app.MapGet("/chat-forward-attachments/{id:int}/download", [Authorize] async (int id, int? inline, HttpContext http, ChatService chat, IWebHostEnvironment environment) =>
{
    var user = http.User.ToCurrentUser();
    if (user is null) return Results.Forbid();

    var attachment = await chat.GetForwardAttachmentForDownloadAsync(user, id);
    if (attachment is null)
    {
        return Results.NotFound();
    }

    var uploadsRoot = Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"));
    var relativePath = attachment.StoredPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
    var filePath = Path.GetFullPath(Path.Combine(environment.WebRootPath, relativePath));
    if (!filePath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
    {
        return Results.NotFound();
    }

    var contentType = string.IsNullOrWhiteSpace(attachment.ContentType)
        ? "application/octet-stream"
        : attachment.ContentType;
    if (inline == 1 && string.Equals(attachment.DisplayKind, "image", StringComparison.OrdinalIgnoreCase))
    {
        return Results.File(File.OpenRead(filePath), contentType, enableRangeProcessing: true);
    }

    return Results.File(File.OpenRead(filePath), contentType, attachment.FileName, enableRangeProcessing: true);
});

app.Run();

static async Task<IResult> CreateAttachmentZipAsync(
    IReadOnlyList<ZipAttachmentItem> attachments,
    IWebHostEnvironment environment,
    HttpContext http,
    string zipName)
{
    if (attachments.Count == 0)
    {
        return Results.NotFound();
    }

    var uploadsRoot = Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"));
    var tempPath = Path.Combine(Path.GetTempPath(), $"websystem-images-{Guid.NewGuid():N}.zip");
    var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var addedCount = 0;

    try
    {
        await using (var output = File.Create(tempPath))
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false))
        {
            foreach (var attachment in attachments)
            {
                var relativePath = attachment.StoredPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
                var filePath = Path.GetFullPath(Path.Combine(environment.WebRootPath, relativePath));
                if (!filePath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
                {
                    continue;
                }

                var entryName = GetUniqueZipEntryName(SanitizeZipEntryName(attachment.FileName), usedNames);
                archive.CreateEntryFromFile(filePath, entryName, CompressionLevel.Fastest);
                addedCount++;
            }
        }

        if (addedCount == 0)
        {
            TryDeleteFile(tempPath);
            return Results.NotFound();
        }

        http.Response.OnCompleted(() =>
        {
            TryDeleteFile(tempPath);
            return Task.CompletedTask;
        });

        return Results.File(File.OpenRead(tempPath), "application/zip", zipName, enableRangeProcessing: true);
    }
    catch
    {
        TryDeleteFile(tempPath);
        throw;
    }
}

static string SanitizeZipEntryName(string fileName)
{
    var clean = Path.GetFileName(fileName);
    foreach (var invalid in Path.GetInvalidFileNameChars())
    {
        clean = clean.Replace(invalid, '_');
    }

    return string.IsNullOrWhiteSpace(clean) ? "image" : clean;
}

static string SanitizeDownloadFileName(string fileName)
{
    var clean = fileName.Trim();
    foreach (var invalid in Path.GetInvalidFileNameChars())
    {
        clean = clean.Replace(invalid, '_');
    }

    clean = clean.Trim().Trim('.');
    return string.IsNullOrWhiteSpace(clean) ? "document" : clean;
}

static string GetUniqueZipEntryName(string fileName, HashSet<string> usedNames)
{
    if (usedNames.Add(fileName))
    {
        return fileName;
    }

    var name = Path.GetFileNameWithoutExtension(fileName);
    var extension = Path.GetExtension(fileName);
    for (var index = 2; ; index++)
    {
        var candidate = $"{name}-{index}{extension}";
        if (usedNames.Add(candidate))
        {
            return candidate;
        }
    }
}

static void TryDeleteFile(string path)
{
    try
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
    catch
    {
        // 临时压缩包清理采用尽力而为策略，忽略清理失败异常
    }
}

public sealed record CellUpdate(int RowNo, int ColNo, string? Value);
public sealed record WorkbookSaveRequest(string? ContentJson, IReadOnlyList<DocumentMentionDraft>? Mentions);
public sealed record DocumentRenameRequest(string? Title);
public sealed record ZipAttachmentItem(string FileName, string StoredPath);
public sealed record DirectChatRequest(int TargetUserId);
public sealed record CreateGroupRequest(string? Title, IReadOnlyList<int>? MemberUserIds);
public sealed record RenameGroupRequest(string? Title);
public sealed record AddGroupMembersRequest(IReadOnlyList<int>? UserIds);
public sealed record BatchRemoveGroupMembersRequest(IReadOnlyList<int>? UserIds);
public sealed record TransferGroupOwnerRequest(int NewOwnerUserId);
public sealed record ToggleConversationFlagRequest(bool Enabled);
public sealed record MarkMentionReadRequest(long? MessageId);
public sealed record SendChatMessageRequest(
    string? MessageType,
    string? Content,
    string? CodeContent,
    string? CodeLanguage,
    long? ReplyToMessageId,
    string? UploadId,
    IReadOnlyList<string>? ImageUploadIds,
    IReadOnlyList<string>? FileUploadIds,
    IReadOnlyList<int>? MentionedUserIds,
    bool? IsMentionAll);
public sealed record MarkChatReadRequest(long? UpToMessageId, bool? ClearMentions);
public sealed record BatchDeleteChatMessagesRequest(IReadOnlyList<long>? MessageIds);
public sealed record ForwardChatMessagesRequest(
    int SourceConversationId,
    IReadOnlyList<long>? MessageIds,
    string? Mode,
    IReadOnlyList<int>? TargetConversationIds,
    IReadOnlyList<int>? TargetUserIds,
    string? Comment);

/// <summary>
/// 轻量级原生 WebSocket 表格单元格广播集线器
/// </summary>
public sealed class TableSocketHub
{
    private readonly Dictionary<int, List<WebSocket>> _sockets = [];
    private readonly object _lock = new();

    public async Task AttachAsync(int documentId, WebSocket socket)
    {
        lock (_lock)
        {
            if (!_sockets.TryGetValue(documentId, out var sockets))
            {
                sockets = [];
                _sockets[documentId] = sockets;
            }
            sockets.Add(socket);
        }

        var buffer = new byte[16 * 1024];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                while (!result.EndOfMessage && socket.State == WebSocketState.Open)
                {
                    result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                }
            }
        }
        finally
        {
            lock (_lock)
            {
                if (_sockets.TryGetValue(documentId, out var sockets))
                {
                    sockets.Remove(socket);
                    if (sockets.Count == 0)
                    {
                        _sockets.Remove(documentId);
                    }
                }
            }

            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
                }
                catch (WebSocketException)
                {
                }
            }
        }
    }

    public async Task BroadcastAsync(int documentId, string message)
    {
        List<WebSocket> sockets;
        lock (_lock)
        {
            sockets = _sockets.TryGetValue(documentId, out var list) ? list.ToList() : [];
        }

        var bytes = Encoding.UTF8.GetBytes(message);
        var dead = new List<WebSocket>();
        foreach (var socket in sockets.Where(x => x.State == WebSocketState.Open))
        {
            try
            {
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch (WebSocketException)
            {
                dead.Add(socket);
            }
        }

        if (dead.Count == 0)
        {
            return;
        }

        lock (_lock)
        {
            if (!_sockets.TryGetValue(documentId, out var list))
            {
                return;
            }

            foreach (var socket in dead)
            {
                list.Remove(socket);
            }

            if (list.Count == 0)
            {
                _sockets.Remove(documentId);
            }
        }
    }
}
