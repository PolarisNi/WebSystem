using System.Text;

namespace WebSystem.Tests;

public sealed class AnnouncementModalLayoutTests
{
    [Fact]
    public void AnnouncementDialogSitsCloserToViewportTop()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains(".announcement-modal", styles);
        Assert.Contains("place-items: start center", styles);
        Assert.Contains("padding-top: clamp(72px, 16vh, 168px)", styles);
        Assert.DoesNotContain("padding-top: clamp(110px, 28vh, 260px)", styles);
    }

    [Fact]
    public void GlobalShellSupportsFloatingHeaderSidebarPinStrategyAAndRightRailOverflow()
    {
        var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("GetAnnouncementsAsync(20)", layout);
        Assert.Contains("data-sidebar-pin", layout);
        Assert.Contains("websystem.sidebarPinned", layout);
        Assert.Contains("data-online-limit=\"@onlinePreviewLimit\"", layout);
        Assert.Contains("data-online-expand", layout);
        Assert.Contains("data-online-collapse", layout);
        Assert.Contains("data-announcement-toggle", layout);
        Assert.Contains("announcement-dialog-topbar", layout);
        Assert.Contains("websystem.sidebarPinned", scripts);
        Assert.Contains("online-member-chip", scripts);
        Assert.Contains("data-announcement-toggle", scripts);
        Assert.Contains("body:not(.table-body) .app-content .sticky-bar", styles);
        Assert.Contains("body.sidebar-pinned:not(.table-body) .app-shell", styles);
        Assert.Contains(".online-card.is-expanded .online-avatar-row", styles);
        Assert.Contains(".announcement-rail-card.is-expanded .announcement-rail-item.is-overflow", styles);
    }

    [Fact]
    public void SidebarCardFixNotificationsAndAdminRedesignContractsHold()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var adminCss = ReadRepoFile("source", "wwwroot", "css", "admin-perm.css");
        var notifications = ReadRepoFile("source", "Pages", "Notifications.cshtml");
        var admin = ReadRepoFile("source", "Pages", "Admin.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("body:not(.table-body) .x-sidebar", styles);
        Assert.Contains("body.table-body .x-sidebar", styles);
        Assert.Contains("display: none;", styles[styles.IndexOf(".x-sidebar-pin", StringComparison.Ordinal)..]);
        Assert.DoesNotContain(".account-popover span {", styles);
        Assert.Contains(".account-popover > span", styles);
        Assert.Contains(".account-popover-head .avatar", styles);
        Assert.Contains("data-notif-filter-bar", notifications);
        Assert.Contains("data-notif-row", notifications);
        Assert.Contains("data-confirm=", notifications);
        Assert.Contains("document_mention", notifications);
        Assert.Contains("在表格中提到了你", notifications);

        Assert.Contains("data-admin-user-filter", admin);
        Assert.Contains("data-admin-reset", admin);
        Assert.Contains("data-ann-composer-toggle", admin);
        Assert.Contains("data-ann-list-search", admin);
        Assert.Contains("data-ann-edit-toggle", admin);
        Assert.Contains(".account-detail-card", adminCss);
        Assert.Contains(".announcement-accordion-list", adminCss);
        Assert.Contains("data-notif-filter-bar", scripts);
        Assert.Contains("data-admin-user-filter", scripts);
        Assert.Contains("data-ann-edit-toggle", scripts);
    }

    [Fact]
    public void LoginPageUsesMinimalDarkArtSplitLayoutAndTwoRowPasswordConfirm()
    {
        var login = ReadRepoFile("source", "Pages", "Login.cshtml");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var artPath = Path.Combine(RepoRoot(), "source", "wwwroot", "img", "login-minimal-dark-art.jpg");

        Assert.True(File.Exists(artPath));
        Assert.Contains("login-card", login);
        Assert.Contains("login-art-panel", login);
        Assert.Contains("login-minimal-dark-art.jpg", login);
        Assert.Contains("data-login-tab=\"login\"", login);
        Assert.Contains("data-login-tab=\"password\"", login);
        Assert.Contains("data-password-new", login);
        Assert.Contains("data-password-confirm", login);
        Assert.Contains("asp-page-handler=\"ChangePassword\"", login);
        Assert.DoesNotContain("password-fold", login);
        Assert.Contains(".login-card", styles);
        Assert.Contains(".login-art-panel", styles);
        Assert.Contains(".login-art-img", styles);
        Assert.Contains("data-login-tab", scripts);
        Assert.Contains("data-password-new", scripts);
        Assert.Contains("data-pwd-rule-match", scripts);
    }

    [Fact]
    public void SixUiPolishFixesContractsHold()
    {
        var docs = ReadRepoFile("source", "Pages", "Documents.cshtml");
        var docsCode = ReadRepoFile("source", "Pages", "Documents.cshtml.cs");
        var upload = ReadRepoFile("source", "Pages", "Quiz", "Upload.cshtml");
        var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");
        var admin = ReadRepoFile("source", "Pages", "Admin.cshtml");
        var adminCss = ReadRepoFile("source", "wwwroot", "css", "admin-perm.css");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("docs-date-range", docs);
        Assert.Contains("<select name=\"creator\"", docs);
        Assert.Contains("<select name=\"tag\"", docs);
        Assert.DoesNotContain("class=\"document-filter ", docs);
        Assert.Contains("AvailableCreators", docsCode);
        Assert.Contains("AvailableTags", docsCode);

        Assert.Contains("data-auto-submit", upload);
        Assert.DoesNotContain(">筛选<", upload);

        Assert.Contains("websystem.scrollKeep", layout);
        Assert.Contains("websystem.scrollKeep", scripts);
        Assert.Contains("__wsSaveScroll", scripts);

        Assert.Contains(".ui-select", styles);
        Assert.Contains(".ui-select-native {\r\n  display: none !important;\r\n}", styles.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        Assert.Contains("ui-select-trigger", scripts);
        Assert.Contains("ui-select:sync", scripts);
        Assert.Contains("associatedLabels", scripts);
        Assert.Contains("select.setAttribute(\"aria-hidden\", \"true\")", scripts);
        Assert.True(scripts.IndexOf("wrapper.appendChild(trigger);", StringComparison.Ordinal) < scripts.IndexOf("wrapper.appendChild(select);", StringComparison.Ordinal));
        Assert.Contains(".doc-editors-popover::after", styles);
        Assert.Contains(".doc-editors-popover-list::-webkit-scrollbar", styles);
        var popoverHoverIdx = styles.IndexOf(".doc-avatar-stack-wrap:hover .doc-editors-popover", StringComparison.Ordinal);
        Assert.True(popoverHoverIdx >= 0);
        Assert.Contains("pointer-events: auto;", styles[popoverHoverIdx..(popoverHoverIdx + 220)]);

        Assert.Contains("role-seg-group", admin);
        Assert.Contains("account-setting-row", admin);
        Assert.Contains("ann-upload-btns-grid", admin);
        Assert.Contains("admin-paper-board", admin);
        Assert.Contains("admin-paper-row", admin);
        Assert.Contains(".role-seg-group", adminCss);
        Assert.Contains(".account-setting-row", adminCss);
        Assert.Contains(".ann-upload-btns-grid", adminCss);
        Assert.Contains(".admin-paper-board", adminCss);
        Assert.Contains(".admin-paper-row", adminCss);
    }

    [Fact]
    public void ModalZIndexHierarchyAnnouncementAttachmentsAndQuizReviewHold()
    {
        var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var quizCss = ReadRepoFile("source", "wwwroot", "css", "quiz.css");
        var admin = ReadRepoFile("source", "Pages", "Admin.cshtml");
        var adminCss = ReadRepoFile("source", "wwwroot", "css", "admin-perm.css");
        var result = ReadRepoFile("source", "Pages", "Quiz", "Result.cshtml");

        var asideEnd = layout.IndexOf("</aside>", StringComparison.Ordinal);
        var annModalIdx = layout.IndexOf("data-announcement-modal", StringComparison.Ordinal);
        Assert.True(asideEnd >= 0 && annModalIdx > asideEnd);

        Assert.DoesNotContain("2147483000", styles);
        Assert.Contains("z-index: 200000;", styles);
        Assert.Contains("z-index: 2147483400;", styles);
        Assert.Contains("z-index: 2147483500;", styles);
        Assert.Contains("z-index: 2147483600;", styles);
        Assert.Contains("z-index: 200000;", quizCss);

        Assert.DoesNotContain("data-ann-edit-close", admin);
        Assert.Contains("position: static;", adminCss[adminCss.IndexOf(".announcement-existing-file button", StringComparison.Ordinal)..]);

        Assert.Contains("result-item-head", result);
        Assert.Contains("result-order-badge", result);
        Assert.Contains("✓ 正确答案", result);
        Assert.Contains("✕ 你的错选", result);
        Assert.Contains("score-accuracy-bar", result);
    }

    [Fact]
    public void AdminCreateUserModalAndValidationContractsHold()
    {
        var admin = ReadRepoFile("source", "Pages", "Admin.cshtml");
        var adminCode = ReadRepoFile("source", "Pages", "Admin.cshtml.cs");
        var adminService = ReadRepoFile("source", "Services", "AdminService.cs");
        var adminCss = ReadRepoFile("source", "wwwroot", "css", "admin-perm.css");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("data-admin-create-open", admin);
        Assert.Contains("data-admin-create-user-modal", admin);
        Assert.Contains("asp-page-handler=\"CreateUser\"", admin);
        Assert.Contains("data-admin-create-username", admin);
        Assert.Contains("data-admin-create-password", admin);
        var reviewIndex = admin.IndexOf("题目审核", StringComparison.Ordinal);
        Assert.True(reviewIndex >= 0);
        Assert.DoesNotContain("取消", admin[reviewIndex..]);

        Assert.Contains("OnPostCreateUserAsync", adminCode);
        Assert.Contains("SelectedUserId", adminCode);
        Assert.Contains("初始密码长度不能少于 6 位", adminCode);

        Assert.Contains("CreateUserResult", adminService);
        Assert.Contains("OUTPUT INSERTED.Id", adminService);
        Assert.Contains("2627 or 2601", adminService);

        Assert.Contains(".admin-add-user-btn", adminCss);
        Assert.Contains(".admin-create-modal", adminCss);
        Assert.Contains(".admin-create-dialog", adminCss);
        Assert.Contains("align-items: stretch;", adminCss);
        Assert.Contains(".account-directory-inner", adminCss);
        Assert.Contains(".user-choice-scroll-wrap", adminCss);
        Assert.Contains("overscroll-behavior: contain;", adminCss);
        Assert.Contains("has-more-below", adminCss);

        Assert.Contains("account-directory-inner", admin);
        Assert.Contains("data-admin-user-scroll-wrap", admin);
        Assert.Contains("data-admin-locate-selected", admin);

        Assert.Contains("data-admin-create-user-modal", scripts);
        Assert.Contains("data-admin-create-dup", scripts);
        Assert.Contains("data-admin-locate-selected", scripts);
        Assert.Contains("has-more-below", scripts);
    }

    [Fact]
    public void LayoutUsesHomepageBrandFavicon()
    {
        var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");
        var root = RepoRoot();
        var pngPath = Path.Combine(root, "source", "wwwroot", "img", "favicon.png");
        var icoPath = Path.Combine(root, "source", "wwwroot", "favicon.ico");

        Assert.Contains("href=\"~/img/favicon.png\"", layout);
        Assert.Contains("href=\"~/favicon.ico\"", layout);
        Assert.True(File.Exists(pngPath) && new FileInfo(pngPath).Length > 0);
        Assert.True(File.Exists(icoPath) && new FileInfo(icoPath).Length > 0);
    }

    [Fact]
    public void AdminPageSharesGlobalAppShellColumnWidthWithOtherModules()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.DoesNotContain("body:has(.admin-page) .app-shell", styles);
        Assert.Contains("grid-template-columns: calc(var(--sidebar-collapsed) + 12px) minmax(0, 1100px) 272px;", styles);
        Assert.Contains("grid-template-columns: calc(var(--sidebar-expanded) + 12px) minmax(0, 1100px) 272px;", styles);
        Assert.Contains(".admin-page {\n  background: #f4f6f9;\n}", styles.Replace("\r\n", "\n"));
        Assert.DoesNotContain("rgba(247,249,249,.82)", styles);
    }

    [Fact]
    public void CollapsedNotificationIconStaysCenteredWhenUnreadCountBadgeIsRendered()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css").Replace("\r\n", "\n");

        Assert.Contains("\n.nav-label-count {\n  margin-left: 0;\n  max-width: 0;", styles);
        Assert.DoesNotContain("\n.nav-label-count {\n  margin-left: auto;", styles);
        Assert.Contains("""
            .x-sidebar:hover .nav-label-count,
            .x-sidebar:focus-within .nav-label-count,
            .x-sidebar:has(.account-popover.open) .nav-label-count,
            body.sidebar-pinned:not(.table-body) .x-sidebar .nav-label-count {
              margin-left: auto;
              max-width: 44px;
              opacity: 1;
              padding: 2px 7px;
            }
            """.Replace("\r\n", "\n"), styles);
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
