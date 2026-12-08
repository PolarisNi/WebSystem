using System.Text;
using WebSystem.Services;

namespace WebSystem.Tests;

public sealed class ForumCodeBlockTests
{
    [Fact]
    public void BodyEscapesMarkupAndRendersAChosenLanguageFence()
    {
        var html = ForumContentFormatter.RenderBodyHtml("说明 <script>alert(1)</script>\n```csharp\nConsole.WriteLine(\"<tag>\");\n```\n结尾");

        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("code-block-lang\">C#", html);
        Assert.Contains("language-csharp", html);
        Assert.Contains("Console.WriteLine(&quot;&lt;tag&gt;&quot;);", html);
        Assert.Contains("data-copy-code", html);
        Assert.Contains("data-code-source", html);
    }

    [Fact]
    public void LongCodeShowsTenLinesAndKeepsTheRestForCopyAndFullscreen()
    {
        var lines = string.Join('\n', Enumerable.Range(1, 31).Select(i => $"LINE-{i}"));
        var html = ForumContentFormatter.RenderCodeBlockHtml("python", lines, "app.py", "/attachments/9/download", 2048);
        var codeEnd = html.IndexOf("</code>", StringComparison.Ordinal);
        var visible = html[..codeEnd];

        Assert.Contains("data-collapsed=\"true\"", html);
        Assert.Contains("展开剩余 21 行（共 31 行）", html);
        Assert.Contains("code-block-expand-bar", html);
        Assert.Contains("data-code-fullscreen", html);
        Assert.Contains("/attachments/9/download", html);
        Assert.Contains("共 31 行 · 2 KB", html);
        Assert.Contains("data-code-lines", html);
        Assert.Contains("code-line-numbers", html);
        Assert.Contains("收起", ReadRepoFile("source", "wwwroot", "js", "site.js"));
        Assert.Contains("data-code-modal", ReadRepoFile("source", "wwwroot", "js", "site.js"));
        Assert.Contains(".code-reader-modal", ReadRepoFile("source", "wwwroot", "css", "site.css"));
        Assert.Contains("LINE-10", visible);
        Assert.DoesNotContain("LINE-11", visible);
        Assert.Contains("LINE-31", html[codeEnd..]);
        Assert.Contains("app.py", html);
    }

    [Fact]
    public void CodeBlocksRenderLineNumbersAndTotalLineCountForBothPreviewAndPublished()
    {
        var html = ForumContentFormatter.RenderCodeBlockHtml("csharp", "line1\nline2\nline3", "Demo.cs");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("共 3 行", html);
        Assert.Contains("data-code-lines>1\n2\n3</span>", html);
        Assert.Contains("aria-hidden=\"true\"", html);
        Assert.Contains("code-line-numbers", scripts);
        Assert.Contains("data-code-lines", scripts);
        Assert.Contains("共 ${lines.length} 行", scripts);
        Assert.Contains(".code-line-numbers", styles);
        Assert.Contains("user-select: none", styles);
    }

    [Fact]
    public void ShortCodeStaysExpanded()
    {
        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"ROW-{i}"));
        var html = ForumContentFormatter.RenderCodeBlockHtml("text", lines, null);

        Assert.DoesNotContain("data-code-toggle", html);
        Assert.DoesNotContain("data-collapsed", html);
        Assert.Contains("ROW-10", html);
        Assert.Contains("纯文本", html);
    }

    [Fact]
    public void LanguageChoicesUseACustomMenuAndFollowFileExtensions()
    {
        var toolbar = ReadRepoFile("source", "Pages", "Shared", "_ComposerCodeTools.cshtml");
        var editorPanel = ReadRepoFile("source", "Pages", "Shared", "_ComposerCodeEditor.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("data-code-insert", toolbar);
        Assert.DoesNotContain("data-language-menu", toolbar);

        foreach (var label in new[] { "纯文本", "C#", "C", "C++", "Java", "JavaScript", "TypeScript", "Python", "Go", "SQL", "HTML", "CSS", "JSON", "XML", "Shell" })
        {
            Assert.Contains($">{label}</button>", editorPanel);
            Assert.Contains($"\"{label}\"", scripts);
        }

        Assert.Contains("data-language-menu", editorPanel);
        Assert.Contains("data-language-search", editorPanel);
        Assert.Contains("name=\"sourceLanguage\"", editorPanel);
        Assert.Contains("data-code-tray", editorPanel);
        Assert.DoesNotContain("<select", editorPanel);
        Assert.DoesNotContain("data-source-input", editorPanel);
        Assert.DoesNotContain("cloneNode", scripts);
        Assert.Contains("code-block-lang", scripts);
        Assert.Contains("flex-flow: row nowrap", styles);
        Assert.Contains("grid-template-columns: repeat(2, minmax(0, 1fr))", styles);
        Assert.Contains("white-space: nowrap", styles);
        Assert.Contains("grid-template-columns: 44px minmax(0, 1fr);", styles);
        Assert.Contains("overflow-x: auto", styles);
        Assert.Equal("csharp", SourceFilePolicy.LanguageForFileName("Program.cs"));
        Assert.Equal("html", SourceFilePolicy.LanguageForFileName("index.html"));
        Assert.Equal("javascript", SourceFilePolicy.LanguageForFileName("app.js"));
        Assert.Equal("typescript", SourceFilePolicy.LanguageForFileName("app.ts"));
        Assert.Equal("cpp", SourceFilePolicy.LanguageForFileName("main.cpp"));
        Assert.Equal("shell", SourceFilePolicy.LanguageForFileName("deploy.sh"));
        Assert.Equal("json", SourceFilePolicy.LanguageForFileName("app.json"));
        Assert.Equal("text", SourceFilePolicy.LanguageForFileName("notes.md"));
        Assert.Equal("csharp", SourceFilePolicy.NormalizeLanguage("C#"));
        Assert.Equal("rust", SourceFilePolicy.NormalizeLanguage("rs"));
        Assert.Equal("kotlin", SourceFilePolicy.NormalizeLanguage("kt"));
        Assert.Equal("yaml", SourceFilePolicy.NormalizeLanguage("yml"));
        Assert.Equal("HALCON", SourceFilePolicy.NormalizeLanguage("HALCON"));
        Assert.Equal("HALCON", CodeLanguages.Label("HALCON"));
        Assert.Equal("plaintext", CodeLanguages.HighlightName("HALCON"));
        Assert.Equal("text", SourceFilePolicy.NormalizeLanguage("<script>"));
        Assert.Contains("data-language-recent", editorPanel);
        Assert.Contains("data-language-custom", editorPanel);
        Assert.Contains("detectLanguageFromCode", scripts);
        Assert.Contains("websystem.recentCodeLangs", scripts);
    }

    [Fact]
    public void MarkdownBodyRendersFormattingAndBlocksUnsafeLinksAndHtml()
    {
        var md = """
            ## 调试总结
            - 确认 **亚像素** 与 *滤波* 参数，移除 ~~旧方案~~
            - [x] 已验证 `EdgesSubPix`
            > 注意 <img src=x onerror=alert(1)>
            | 参数 | 默认值 |
            | --- | --- |
            | sigma | 1.2 |
            [安全链接](https://example.com/doc) [危险链接](javascript:alert(1))
            """;

        var html = ForumContentFormatter.RenderBodyHtml(md);

        Assert.Contains("<h2>调试总结</h2>", html);
        Assert.Contains("<strong>亚像素</strong>", html);
        Assert.Contains("<em>滤波</em>", html);
        Assert.Contains("<del>旧方案</del>", html);
        Assert.Contains("md-task-item", html);
        Assert.Contains("<code class=\"md-inline\">EdgesSubPix</code>", html);
        Assert.Contains("<blockquote>", html);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("<table>", html);
        Assert.Contains("<th>参数</th>", html);
        Assert.Contains("<td>1.2</td>", html);
        Assert.Contains("href=\"https://example.com/doc\"", html);
        Assert.DoesNotContain("href=\"javascript:", html);
    }

    [Fact]
    public void AppendCodeBlocksCombinesStagedBlocksCleanly()
    {
        var onlyCode = ForumContentFormatter.AppendCodeBlocks("", ["C#"], ["Console.WriteLine(1);"]);
        Assert.Equal("```csharp\nConsole.WriteLine(1);\n```", onlyCode);

        var combined = ForumContentFormatter.AppendCodeBlocks("## 标题", ["py", "sql"], ["print(1)", "SELECT 1;"]);
        Assert.Contains("## 标题", combined);
        Assert.Contains("```python\nprint(1)\n```", combined);
        Assert.Contains("```sql\nSELECT 1;\n```", combined);
    }

    [Fact]
    public void LanguageMenuHoverStaysReadableAndSelectedLooksDifferent()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");

        Assert.Contains("""
            .code-language-trigger:hover,
            .code-language-trigger:focus-visible {
              background: var(--soft);
              color: var(--text);
            """, styles);
        Assert.Contains("""
            .code-language-trigger[aria-expanded="true"],
            .code-language-trigger[aria-expanded="true"]:hover,
            .code-language-trigger[aria-expanded="true"]:focus-visible {
              background: #e8f5fe;
              color: var(--text);
            """, styles);
        Assert.Contains("""
            .code-language-menu button:hover,
            .code-language-menu button:focus-visible {
              background: var(--soft);
              color: var(--text);
            }
            """, styles);
        Assert.Contains("""
            .code-language-menu button[aria-selected="true"],
            .code-language-menu button[aria-selected="true"]:hover,
            .code-language-menu button[aria-selected="true"]:focus-visible {
              background: #e8f5fe;
              color: var(--text);
              font-weight: 800;
            }
            """, styles);
        Assert.Contains("content: \"✓\"", styles);
        Assert.DoesNotContain(".code-language-trigger:hover { background: #272c30", styles);
    }

    [Fact]
    public void SourcePolicyKeepsCommonExtensionsInlineOnlyUnderOneMegabyte()
    {
        Assert.True(SourceFilePolicy.IsSourceExtension("Program.cs"));
        Assert.False(SourceFilePolicy.IsSourceExtension("archive.zip"));
        Assert.True(SourceFilePolicy.CanInline("source", 1_048_576));
        Assert.False(SourceFilePolicy.CanInline("source", 1_048_577));
        Assert.False(SourceFilePolicy.CanInline("file", 20));
        Assert.Equal("text", SourceFilePolicy.NormalizeLanguage("<script>"));
        Assert.Equal("csharp", SourceFilePolicy.NormalizeLanguage(" csharp "));
    }

    [Fact]
    public void SourceUploadTokenCarriesTheChosenLanguage()
    {
        var batch = SourceFilePolicy.ReadUploads(["abc|python", "abc|sql", " ", "def"]);

        Assert.Equal(["abc", "def"], batch.Ids);
        Assert.Equal("python", batch.Languages["abc"]);
        Assert.Equal("text", batch.Languages["def"]);
    }

    [Fact]
    public void InlineSourceReadsUtf8TextInsideUploadsAndRejectsBinaryOrOversizedFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "websystem-inline-" + Guid.NewGuid().ToString("N"));
        var uploads = Path.Combine(root, "uploads");
        Directory.CreateDirectory(uploads);
        try
        {
            var sourcePath = Path.Combine(uploads, "sample.cs");
            File.WriteAllText(sourcePath, "var x = \"<tag>\";", new UTF8Encoding(false));
            Assert.True(ForumContentFormatter.TryReadInlineSource(root, "/uploads/sample.cs", new FileInfo(sourcePath).Length, "source", out var text));
            Assert.Contains("<tag>", text);

            var binaryPath = Path.Combine(uploads, "binary.cs");
            File.WriteAllBytes(binaryPath, [0x41, 0x00, 0x42]);
            Assert.False(ForumContentFormatter.TryReadInlineSource(root, "/uploads/binary.cs", 3, "source", out _));

            var outside = Path.Combine(root, "secret.cs");
            File.WriteAllText(outside, "nope");
            Assert.False(ForumContentFormatter.TryReadInlineSource(root, "/secret.cs", 4, "source", out _));
            Assert.False(ForumContentFormatter.TryReadInlineSource(root, "/uploads/sample.cs", 2_000_000, "source", out _));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ForumPagesReuseCanPostAndChunkedSourceUploads()
    {
        var posts = ReadRepoFile("source", "Pages", "Posts.cshtml.cs");
        var post = ReadRepoFile("source", "Pages", "Post.cshtml.cs");
        var postPage = ReadRepoFile("source", "Pages", "Post.cshtml");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("if (!user.CanPost)", posts);
        Assert.Contains("if (!user.CanPost)", post);
        Assert.Contains("uploadedSources", posts);
        Assert.Contains("uploadedSources", post);
        Assert.Contains("@if (currentUser.CanPost)", postPage);
        Assert.Contains("displayKind: \"source\"", scripts);
        Assert.Contains("data-copy-code", scripts);
        Assert.Contains("data-code-source", scripts);
        Assert.Contains("source?.value", scripts);
        Assert.Contains("languageByExtension", scripts);
        Assert.Contains("hljs.highlight", scripts);
        Assert.Contains("execCommand(\"copy\")", scripts);
        Assert.Contains("isSecureContext", scripts);
        Assert.Contains("lineNumbers: true", scripts);
        Assert.Contains("放入代码窗口", scripts);
        Assert.Contains("codeBlockLanguage", scripts);
        Assert.Contains("codeBlockContent", scripts);
        Assert.Contains("codeBlockLanguage", posts);
        Assert.Contains("codeBlockLanguage", post);
        Assert.Contains("text/x-csharp", scripts);
        Assert.DoesNotContain("data-source-input", scripts);
        Assert.DoesNotContain("eval(", scripts);

        var layout = ReadRepoFile("source", "Pages", "Shared", "_Layout.cshtml");
        var postsPage = ReadRepoFile("source", "Pages", "Posts.cshtml");
        var library = ReadRepoFile("source", "wwwroot", "lib", "highlight.js", "highlight.min.js");
        var editor = ReadRepoFile("source", "wwwroot", "lib", "codemirror", "codemirror.js");
        Assert.Contains("~/lib/highlight.js/highlight.min.js", layout);
        Assert.Contains("~/lib/highlight.js/github.min.css", layout);
        Assert.Contains("~/lib/codemirror/codemirror.js", layout);
        Assert.Contains("~/lib/codemirror/codemirror.css", layout);
        Assert.DoesNotContain("cdn", layout, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("jsdelivr", layout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("accept=\".pdf,.doc,.docx,.xls,.xlsx,.xlsm,.csv,.ppt,.pptx,.zip,.rar,.7z,.txt,.c,", postsPage);
        Assert.Contains("class=\"composer-inputs\"", postsPage);
        Assert.Contains("data-md-mode=\"preview\"", postsPage);
        Assert.Contains("data-md-preview", postsPage);
        Assert.Contains("_ComposerCodeEditor", postsPage);
        Assert.Contains("_ComposerCodeEditor", postPage);
        Assert.Contains("data-lightbox-item", postsPage);
        Assert.DoesNotContain("target=\"_blank\"", postsPage);
        Assert.Contains("data-lightbox-item", postPage);
        Assert.DoesNotContain("target=\"_blank\"", postPage);
        Assert.Contains("composer-media-tray", scripts);
        Assert.Contains("composer-file-tray", scripts);
        Assert.Contains("renderCodeTray", scripts);
        Assert.Contains("openImageLightbox", scripts);
        var siteCss = ReadRepoFile("source", "wwwroot", "css", "site.css");
        Assert.Contains(".composer-inputs:focus-within", siteCss);
        Assert.Contains(".composer-media-tray", siteCss);
        Assert.Contains(".composer-file-tray", siteCss);
        Assert.Contains(".composer-code-tray", siteCss);
        Assert.Contains(".forum-markdown", siteCss);
        Assert.Contains(".image-lightbox", siteCss);
        Assert.Contains("data-forum-filter-bar", postsPage);
        Assert.Contains("data-forum-filter=\"code\"", postsPage);
        Assert.Contains("data-forum-filter=\"media\"", postsPage);
        Assert.Contains("data-forum-filter=\"poll\"", postsPage);
        Assert.Contains("post-feed-card", postsPage);
        Assert.Contains("post-feed-card detail", postPage);
        Assert.Contains("post-card-head", postPage);
        Assert.Contains("data-forum-filter-bar", scripts);
        Assert.Contains(".tweet-card.post-feed-card", siteCss);
        Assert.Contains(".forum-filter-pill.active", siteCss);
        Assert.Contains("Highlight.js v11.11.1", library);
        Assert.Contains("csharp", library);
        Assert.Contains("CodeMirror", editor);
    }

    [Fact]
    public void UploadedSourceIsInlinedOnlyWhenItIsSmallUtf8Text()
    {
        var root = Path.Combine(Path.GetTempPath(), "websystem-classify-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var sourcePath = Path.Combine(root, "Program.cs");
            File.WriteAllText(sourcePath, "var x = 1;\n", new UTF8Encoding(false));
            var (kind, language) = SourceFilePolicy.ClassifyAttachment("file", sourcePath, "Program.cs", "python");
            Assert.Equal("source", kind);
            Assert.Equal("python", language);

            var binaryPath = Path.Combine(root, "native.cs");
            File.WriteAllBytes(binaryPath, [0x61, 0x00, 0x62]);
            var binary = SourceFilePolicy.ClassifyAttachment("source", binaryPath, "native.cs", "csharp");
            Assert.Equal("file", binary.DisplayKind);
            Assert.Null(binary.InlineLanguage);

            var pdfPath = Path.Combine(root, "notes.pdf");
            File.WriteAllText(pdfPath, "hello");
            var pdf = SourceFilePolicy.ClassifyAttachment("file", pdfPath, "notes.pdf", null);
            Assert.Equal("file", pdf.DisplayKind);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CodeEditorScrollContainerOwnsHeightBoundsInsteadOfCodeMirrorWrapper()
    {
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css");
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");

        Assert.Contains("""
            .composer .CodeMirror,
            .reply-box .CodeMirror,
            .reply-inline-form .CodeMirror {
              height: auto;
              font-family: ui-monospace, SFMono-Regular, Consolas, monospace;
              font-size: 13px;
              line-height: 1.5;
            }
            """, styles);
        Assert.Contains("""
            .composer .CodeMirror-scroll,
            .reply-box .CodeMirror-scroll,
            .reply-inline-form .CodeMirror-scroll {
              height: auto;
              min-height: 112px;
              max-height: 320px;
            }
            """, styles);
        Assert.Contains("viewportMargin: 20", scripts);
        Assert.DoesNotContain("viewportMargin: Infinity", scripts);
    }

    [Fact]
    public void ImageLightboxSupportsPointerDragPanningAndResetsCleanly()
    {
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var styles = ReadRepoFile("source", "wwwroot", "css", "site.css").Replace("\r\n", "\n");

        Assert.Contains("pointerdown", scripts);
        Assert.Contains("pointermove", scripts);
        Assert.Contains("pointerup", scripts);
        Assert.Contains("setPointerCapture", scripts);
        Assert.Contains("translate3d(", scripts);
        Assert.Contains("is-dragging", scripts);
        Assert.Contains("按住拖动图片", scripts);
        Assert.Contains("touch-action: none;", styles);
        Assert.Contains("cursor: grab;", styles);
        Assert.Contains("""
            .image-lightbox-img.is-dragging {
              transition: none;
              cursor: grabbing;
            }
            """.Replace("\r\n", "\n"), styles);
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
