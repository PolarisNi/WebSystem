using System.Text;
using WebSystem.Data;
using WebSystem.Services;

namespace WebSystem.Tests;

/// <summary>
/// 即时聊天模块规则、建表脚本、实时接口与前端契约测试
/// </summary>
public sealed class ChatModuleTests
{
    [Fact]
    public void BuildDirectKeyNormalizesOrderAndRejectsSelfOrInvalidIds()
    {
        Assert.Equal("3:12", ChatRules.BuildDirectKey(12, 3));
        Assert.Equal("3:12", ChatRules.BuildDirectKey(3, 12));
        Assert.Throws<ChatValidationException>(() => ChatRules.BuildDirectKey(5, 5));
        Assert.Throws<ChatValidationException>(() => ChatRules.BuildDirectKey(0, 5));
        Assert.Throws<ChatValidationException>(() => ChatRules.BuildDirectKey(5, -1));
    }

    [Fact]
    public void CanRecallEnforcesSenderOwnershipAndTwoMinuteWindow()
    {
        var created = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

        Assert.True(ChatRules.CanRecall(7, 7, false, created, created.AddSeconds(30)));
        Assert.True(ChatRules.CanRecall(7, 7, false, created, created.AddMinutes(2)));
        Assert.False(ChatRules.CanRecall(7, 7, false, created, created.AddMinutes(2).AddSeconds(1)));
        Assert.False(ChatRules.CanRecall(7, 8, false, created, created.AddSeconds(10)));
        Assert.False(ChatRules.CanRecall(7, 7, true, created, created.AddSeconds(10)));
    }

    [Fact]
    public void PreviewTextAndGroupTitleFormatAllMessageTypesCleanly()
    {
        Assert.Equal("撤回了一条消息", ChatRules.BuildPreviewText("text", "原始内容", true, null, null));
        Assert.Equal("[图片]", ChatRules.BuildPreviewText("image", "", false, null, "pic.png"));
        Assert.Equal("[文件] spec.pdf", ChatRules.BuildPreviewText("file", "", false, null, "spec.pdf"));
        Assert.Equal("[代码 · C#] Console.WriteLine(1);", ChatRules.BuildPreviewText("code", "\nConsole.WriteLine(1);\nConsole.WriteLine(2);", false, "csharp", null));
        Assert.Equal("第一行 第二行", ChatRules.BuildPreviewText("text", "第一行\r\n第二行", false, null, null));
        Assert.Equal("研发群", ChatRules.NormalizeGroupTitle("  研发群  ", ["张三", "李四"]));
        Assert.Equal("张三、李四、王五 等群聊", ChatRules.NormalizeGroupTitle(null, ["张三", "李四", "王五", "赵六"]));
    }

    [Fact]
    public void EmbeddedChatSchemaDefinesRequiredTablesAndIndexes()
    {
        var sql = ChatSchema.Sql;

        Assert.Contains("CREATE TABLE ChatConversations", sql);
        Assert.Contains("CREATE TABLE ChatMembers", sql);
        Assert.Contains("CREATE TABLE ChatMessages", sql);
        Assert.Contains("CREATE TABLE ChatAttachments", sql);
        Assert.Contains("CREATE TABLE ChatMessageDeletions", sql);
        Assert.Contains("CREATE TABLE ChatMessageMentions", sql);
        Assert.Contains("IsPinned", sql);
        Assert.Contains("PinnedAt", sql);
        Assert.Contains("IsMuted", sql);
        Assert.Contains("ManualUnread", sql);
        Assert.Contains("HiddenAt", sql);
        Assert.Contains("CodeContent", sql);
        Assert.Contains("UX_ChatConversations_DirectKey", sql);
        Assert.Contains("IX_ChatMessages_Conversation", sql);
        Assert.Contains("IX_ChatMembers_User", sql);
        Assert.Contains("IX_ChatMessageDeletions_User", sql);
        Assert.Contains("IX_ChatMessageMentions_Target", sql);
        Assert.Contains("CREATE TABLE ChatForwardBundles", sql);
        Assert.Contains("CREATE TABLE ChatForwardItems", sql);
        Assert.Contains("CREATE TABLE ChatForwardAttachments", sql);
        Assert.Contains("ForwardBundleId", sql);
    }

    [Fact]
    public void RichPreviewMentionResolutionUnreadAndGroupPermissionRulesBehaveAsSpecified()
    {
        // 1. 混排消息摘要（文本 + 多图 + 文件 + 代码块）
        Assert.Equal("[3张图片]", ChatRules.BuildRichPreviewText("image", "", false, null, null, 3, 0, null));
        Assert.Equal("请核对参数 [2张图片] [代码 · C#]", ChatRules.BuildRichPreviewText("mixed", "请核对参数", false, "var x = 1;", "csharp", 2, 0, null));
        Assert.Equal("[文件] 方案.pdf (+1个文件)", ChatRules.BuildRichPreviewText("file", "", false, null, null, 0, 2, "方案.pdf"));

        // 2. @ 提及解析：支持 @姓名、@工号、@所有人，自动排除发送者本人，且手动删掉 @ 文本后不再触发
        var members = new (int UserId, string DisplayName, string UserName)[]
        {
            (1, "我", "10001"),
            (2, "张明远", "10012"),
            (3, "林思语", "10025"),
            (4, "陈浩然", "10038")
        };

        var single = ChatRules.ResolveMentionTargets("@张明远 看下这段代码 @我", [2, 3], false, isGroup: true, senderId: 1, members);
        Assert.False(single.IsMentionAll);
        Assert.Equal([2], single.MentionedUserIds);

        var all = ChatRules.ResolveMentionTargets("@所有人 周五下午评审", null, true, isGroup: true, senderId: 1, members);
        Assert.True(all.IsMentionAll);
        Assert.Equal([2, 3, 4], all.MentionedUserIds);

        var cancelled = ChatRules.ResolveMentionTargets("我把 @ 删掉了只发普通回复", [2], false, isGroup: true, senderId: 1, members);
        Assert.False(cancelled.IsMentionAll);
        Assert.Empty(cancelled.MentionedUserIds);

        // 3. 未读与免打扰穿透计算
        var normalUnread = ChatRules.ComputeEffectiveUnread(messageUnreadCount: 0, manualUnread: true, isMuted: false, unreadMentionCount: 0);
        Assert.Equal(1, normalUnread.ConversationBadgeCount);
        Assert.Equal(1, normalUnread.GlobalNavContribution);

        var mutedOrdinary = ChatRules.ComputeEffectiveUnread(messageUnreadCount: 4, manualUnread: false, isMuted: true, unreadMentionCount: 0);
        Assert.Equal(4, mutedOrdinary.ConversationBadgeCount);
        Assert.Equal(0, mutedOrdinary.GlobalNavContribution);

        var mutedWithMention = ChatRules.ComputeEffectiveUnread(messageUnreadCount: 4, manualUnread: false, isMuted: true, unreadMentionCount: 2);
        Assert.Equal(4, mutedWithMention.ConversationBadgeCount);
        Assert.Equal(2, mutedWithMention.GlobalNavContribution);

        // 4. 批量移出群成员权限与防误删保护
        Assert.Throws<ChatValidationException>(() =>
            ChatRules.ValidateBatchRemoveTargets(actorUserId: 3, actorRole: "member", isAdmin: false, ownerUserId: 1, [4]));
        var validRemove = ChatRules.ValidateBatchRemoveTargets(actorUserId: 1, actorRole: "owner", isAdmin: false, ownerUserId: 1, [1, 2, 3, 2]);
        Assert.Equal([2, 3], validRemove);

        // 5. 私聊引用自动 @（isGroup = false 时支持 @对方，但不触发 @所有人）以及按工号 @ 匹配
        var directMention = ChatRules.ResolveMentionTargets("@林思语 请看这个文件", [3], false, isGroup: false, senderId: 1, members);
        Assert.False(directMention.IsMentionAll);
        Assert.Equal([3], directMention.MentionedUserIds);

        var directAllIgnored = ChatRules.ResolveMentionTargets("@所有人 测试", null, true, isGroup: false, senderId: 1, members);
        Assert.False(directAllIgnored.IsMentionAll);
        Assert.Empty(directAllIgnored.MentionedUserIds);

        var byEmployeeId = ChatRules.ResolveMentionTargets("麻烦 @10038 协助核对", null, false, isGroup: true, senderId: 1, members);
        Assert.Equal([4], byEmployeeId.MentionedUserIds);
    }

    [Fact]
    public void OfflineDeploymentChatSqlScriptsStayAlignedWithEmbeddedSchema()
    {
        var dbSql = ReadRepoFile("database", "05_AddChat.sql");
        var deploySql = ReadRepoFile("source", "deployment", "05_AddChat.sql");

        foreach (var script in new[] { dbSql, deploySql })
        {
            Assert.Contains("ChatMessageDeletions", script);
            Assert.Contains("ChatMessageMentions", script);
            Assert.Contains("IsPinned", script);
            Assert.Contains("IsMuted", script);
            Assert.Contains("ManualUnread", script);
            Assert.Contains("HiddenAt", script);
            Assert.Contains("CodeContent", script);
            Assert.Contains("ChatForwardBundles", script);
            Assert.Contains("ChatForwardItems", script);
            Assert.Contains("ChatForwardAttachments", script);
            Assert.Contains("ForwardBundleId", script);
        }
    }

    [Fact]
    public void ForwardBundleTitlePreviewLinesAndLimitRulesBehaveAsSpecified()
    {
        Assert.Equal("「研发讨论群」的聊天记录", ChatRules.BuildForwardBundleTitle("group", "研发讨论群", ["张三", "李四"]));
        Assert.Equal("张三与李四的聊天记录", ChatRules.BuildForwardBundleTitle("direct", null, ["张三", "李四"]));
        Assert.Equal("[聊天记录] 「研发讨论群」的聊天记录", ChatRules.BuildRichPreviewText("forward", "「研发讨论群」的聊天记录", false, null, null, 0, 0, null));

        var previewLines = ChatRules.BuildForwardPreviewLines(
        [
            ("张三", "第一条文本"),
            ("李四", "[文件] 报表.xlsx"),
            ("王五", "[图片]"),
            ("赵六", "[代码 · C#]"),
            ("孙七", "第五条不应出现在前4行预览中")
        ]);
        Assert.Equal(4, previewLines.Count);
        Assert.Equal("张三: 第一条文本", previewLines[0]);
        Assert.Equal("赵六: [代码 · C#]", previewLines[3]);

        Assert.Equal("merged", ChatRules.ValidateAndNormalizeForwardMode("merged", messageCount: 5, targetCount: 3, maxSourceBundleDepth: 2, comment: "请查收"));
        Assert.Equal("separate", ChatRules.ValidateAndNormalizeForwardMode("separate", messageCount: 5, targetCount: 2, maxSourceBundleDepth: 5, comment: null));

        Assert.Throws<ChatValidationException>(() =>
            ChatRules.ValidateAndNormalizeForwardMode("merged", messageCount: 0, targetCount: 1, maxSourceBundleDepth: 0, comment: null));
        Assert.Throws<ChatValidationException>(() =>
            ChatRules.ValidateAndNormalizeForwardMode("merged", messageCount: 51, targetCount: 1, maxSourceBundleDepth: 0, comment: null));
        Assert.Throws<ChatValidationException>(() =>
            ChatRules.ValidateAndNormalizeForwardMode("merged", messageCount: 3, targetCount: 10, maxSourceBundleDepth: 0, comment: null));
        Assert.Throws<ChatValidationException>(() =>
            ChatRules.ValidateAndNormalizeForwardMode("merged", messageCount: 2, targetCount: 1, maxSourceBundleDepth: 5, comment: null));
    }

    [Fact]
    public void ChatHubEndpointsLayoutAndAssetsAreWiredTogether()
    {
        var program = ReadRepoFile("source", "Program.cs");
        var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");
        var siteCss = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var siteJs = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var chatPage = ReadRepoFile("source", "Pages", "Chat.cshtml");
        var chatCss = ReadRepoFile("source", "wwwroot", "css", "chat.css");
        var chatJs = ReadRepoFile("source", "wwwroot", "js", "chat.js");
        var chunkService = ReadRepoFile("source", "Services", "ChunkUploadService.cs");

        Assert.Contains("builder.Services.AddScoped<ChatService>()", program);
        Assert.Contains("app.MapHub<ChatHub>(\"/hubs/chat\")", program);
        Assert.Contains("/api/chat/conversations/direct", program);
        Assert.Contains("/api/chat/conversations/group", program);
        Assert.Contains("/api/chat/conversations/{id:int}/messages", program);
        Assert.Contains("/api/chat/conversations/{id:int}/pin", program);
        Assert.Contains("/api/chat/conversations/{id:int}/mute", program);
        Assert.Contains("/api/chat/conversations/{id:int}/unread", program);
        Assert.Contains("/api/chat/conversations/{id:int}/hide", program);
        Assert.Contains("/api/chat/conversations/{id:int}/mentions/read", program);
        Assert.Contains("/api/chat/conversations/{id:int}/members/remove-batch", program);
        Assert.Contains("/api/chat/conversations/{id:int}/transfer-owner", program);
        Assert.Contains("app.MapDelete(\"/api/chat/conversations/{id:int}\"", program);
        Assert.Contains("/api/chat/messages/{id:long}/recall", program);
        Assert.Contains("app.MapDelete(\"/api/chat/messages/{id:long}\"", program);
        Assert.Contains("ReceiveMention", program);
        Assert.Contains("ReceiveGroupDissolved", program);
        Assert.Contains("/api/chat/search", program);
        Assert.Contains("/chat-attachments/{id:int}/download", program);
        Assert.Contains("/api/chat/messages/forward", program);
        Assert.Contains("/api/chat/conversations/{id:int}/messages/delete-batch", program);
        Assert.Contains("/api/chat/forward-bundles/{bundleId:long}", program);
        Assert.Contains("/chat-forward-attachments/{id:int}/download", program);

        Assert.Contains("asp-page=\"/Chat\"", layout);
        Assert.Contains("data-chat-nav-badge", layout);
        Assert.Contains("var hideRightRail = isDocumentPage || isChat;", layout);
        Assert.Contains("@if (!hideRightRail)", layout);
        Assert.Contains("isForum || isChat", layout);
        Assert.Contains("~/lib/codemirror/codemirror.js", layout);
        Assert.Contains("~/js/chat.js", layout);
        Assert.Contains("~/css/chat.css", layout);

        Assert.Contains("body.chat-body .app-shell", siteCss);
        Assert.Contains("__wsUpdateChatUnread", siteJs);
        Assert.Contains("ReceiveMention", siteJs);
        Assert.Contains("/hubs/chat", siteJs);
        Assert.Contains("ConsumeChatAttachmentsAsync", chunkService);

        Assert.Contains("data-chat-root", chatPage);
        Assert.DoesNotContain("chat-sticky-bar", chatPage);
        Assert.Contains("name=\"_ComposerCodeEditor\"", chatPage);
        Assert.Contains("data-chat-draft-tray", chatPage);
        Assert.Contains("data-chat-mention-pill", chatPage);
        Assert.Contains("data-chat-ctx-menu", chatPage);
        Assert.Contains("data-chat-member-picker", chatPage);
        Assert.Contains("data-chat-transfer-modal", chatPage);
        Assert.Contains(".chat-workspace", chatCss);
        Assert.Contains(".chat-ctx-menu", chatCss);
        Assert.Contains(".chat-member-grid", chatCss);
        Assert.Contains("openImageLightbox", chatJs);
        Assert.Contains("CodeMirror", chatJs);
        Assert.Contains("aroundId=", chatJs);
        Assert.Contains("afterId=", chatJs);
        Assert.Contains("recallMessage", chatJs);
        Assert.Contains("deleteMessageForMe", chatJs);
        Assert.Contains("ReceiveMention", chatJs);
        Assert.Contains("ReceiveGroupDissolved", chatJs);
        Assert.Contains("window.hljs", chatJs);
    }

    [Fact]
    public void EmojiCatalogHasRichUniqueBilingualEntries()
    {
        Assert.True(EmojiCatalog.All.Count >= 280, $"Expected at least 280 emojis, got {EmojiCatalog.All.Count}");
        var distinctSymbols = EmojiCatalog.All.Select(x => x.Symbol).Distinct().Count();
        Assert.Equal(EmojiCatalog.All.Count, distinctSymbols);

        var validCategories = EmojiCatalog.Categories
            .Where(c => c.Key != "all")
            .Select(c => c.Key)
            .ToHashSet(StringComparer.Ordinal);
        Assert.True(validCategories.Count >= 6);

        foreach (var item in EmojiCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Symbol));
            Assert.False(string.IsNullOrWhiteSpace(item.Keywords));
            Assert.Contains(item.Category, validCategories);
        }

        foreach (var category in validCategories)
        {
            var count = EmojiCatalog.All.Count(x => x.Category == category);
            Assert.True(count >= 40, $"Category '{category}' should have at least 40 emojis, got {count}");
        }
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
