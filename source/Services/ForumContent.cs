using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Html;

namespace WebSystem.Services;

/// <summary>
/// 源码附件内联识别策略与语言归一化规则
/// </summary>
public static class SourceFilePolicy
{
    public const long InlineByteLimit = 1_048_576;

    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".c", ".cc", ".cpp", ".cs", ".css", ".go", ".h", ".hpp", ".html", ".java",
        ".js", ".json", ".jsx", ".kt", ".lua", ".md", ".php", ".ps1", ".py", ".rb",
        ".rs", ".sh", ".sql", ".swift", ".ts", ".tsx", ".vue", ".xml", ".yaml", ".yml"
    };

    public static bool IsSourceExtension(string? fileName)
        => Extensions.Contains(Path.GetExtension(fileName ?? ""));

    public static bool CanInline(string? displayKind, long fileSize)
        => string.Equals(displayKind, "source", StringComparison.OrdinalIgnoreCase)
           && fileSize > 0
           && fileSize <= InlineByteLimit;

    public static string NormalizeLanguage(string? language)
        => CodeLanguages.Normalize(language);

    public static string LanguageForFileName(string? fileName)
        => CodeLanguages.FromFileName(fileName);

    public static bool IsUtf8Text(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes.Contains((byte)0))
        {
            return false;
        }

        try
        {
            _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    public static bool IsInlineSourceFile(string absolutePath, string? fileName)
    {
        if (!IsSourceExtension(fileName) || string.IsNullOrWhiteSpace(absolutePath) || !File.Exists(absolutePath))
        {
            return false;
        }

        var info = new FileInfo(absolutePath);
        if (info.Length <= 0 || info.Length > InlineByteLimit)
        {
            return false;
        }

        return IsUtf8Text(File.ReadAllBytes(absolutePath));
    }

    public static (string DisplayKind, string? InlineLanguage) ClassifyAttachment(
        string displayKind,
        string absolutePath,
        string fileName,
        string? requestedLanguage)
    {
        if (!string.Equals(displayKind, "file", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(displayKind, "source", StringComparison.OrdinalIgnoreCase))
        {
            return (displayKind, null);
        }

        if (!IsInlineSourceFile(absolutePath, fileName))
        {
            return ("file", null);
        }

        var language = string.IsNullOrWhiteSpace(requestedLanguage)
            ? LanguageForFileName(fileName)
            : NormalizeLanguage(requestedLanguage);
        return ("source", language);
    }

    public static SourceUploadBatch ReadUploads(IEnumerable<string?> tokens)
    {
        var ids = new List<string>();
        var languages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var token in tokens)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                continue;
            }

            var split = token.Split('|', 2);
            var id = split[0].Trim();
            if (id.Length == 0 || ids.Contains(id))
            {
                continue;
            }

            ids.Add(id);
            languages[id] = NormalizeLanguage(split.Length == 2 ? split[1] : "text");
        }

        return new SourceUploadBatch(ids, languages);
    }
}

public readonly record struct SourceUploadBatch(IReadOnlyList<string> Ids, IReadOnlyDictionary<string, string> Languages);

/// <summary>
/// 支持的代码语言显示名称与高亮标识符映射表
/// </summary>
public static class CodeLanguages
{
    public const int PreviewLineLimit = 10;

    private static readonly Regex CustomLanguagePattern = new(@"^[A-Za-z][A-Za-z0-9_+#.-]{0,23}$", RegexOptions.Compiled);

    public static readonly IReadOnlyList<(string Value, string Label, string Highlight)> Choices =
    [
        ("text", "纯文本", "plaintext"),
        ("csharp", "C#", "csharp"),
        ("c", "C", "c"),
        ("cpp", "C++", "cpp"),
        ("java", "Java", "java"),
        ("kotlin", "Kotlin", "kotlin"),
        ("python", "Python", "python"),
        ("go", "Go", "go"),
        ("rust", "Rust", "rust"),
        ("php", "PHP", "php"),
        ("ruby", "Ruby", "ruby"),
        ("swift", "Swift", "swift"),
        ("objectivec", "Objective-C", "objectivec"),
        ("vbnet", "VB.NET", "vbnet"),
        ("lua", "Lua", "lua"),
        ("perl", "Perl", "perl"),
        ("r", "R", "r"),
        ("wasm", "WebAssembly", "wasm"),
        ("javascript", "JavaScript", "javascript"),
        ("typescript", "TypeScript", "typescript"),
        ("html", "HTML", "xml"),
        ("css", "CSS", "css"),
        ("scss", "SCSS", "scss"),
        ("less", "Less", "less"),
        ("xml", "XML", "xml"),
        ("markdown", "Markdown", "markdown"),
        ("graphql", "GraphQL", "graphql"),
        ("sql", "SQL", "sql"),
        ("json", "JSON", "json"),
        ("yaml", "YAML", "yaml"),
        ("ini", "INI / TOML", "ini"),
        ("shell", "Shell", "bash"),
        ("makefile", "Makefile", "makefile"),
        ("diff", "Diff", "diff")
    ];

    private static readonly Dictionary<string, (string Value, string Label, string Highlight)> ChoiceMap =
        Choices.ToDictionary(choice => choice.Value, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> ExtensionToLanguage = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp",
        [".c"] = "c",
        [".h"] = "c",
        [".cpp"] = "cpp",
        [".cc"] = "cpp",
        [".cxx"] = "cpp",
        [".hpp"] = "cpp",
        [".hh"] = "cpp",
        [".java"] = "java",
        [".kt"] = "kotlin",
        [".kts"] = "kotlin",
        [".js"] = "javascript",
        [".jsx"] = "javascript",
        [".mjs"] = "javascript",
        [".ts"] = "typescript",
        [".tsx"] = "typescript",
        [".py"] = "python",
        [".go"] = "go",
        [".rs"] = "rust",
        [".php"] = "php",
        [".rb"] = "ruby",
        [".swift"] = "swift",
        [".m"] = "objectivec",
        [".mm"] = "objectivec",
        [".vb"] = "vbnet",
        [".lua"] = "lua",
        [".pl"] = "perl",
        [".r"] = "r",
        [".wasm"] = "wasm",
        [".sql"] = "sql",
        [".html"] = "html",
        [".htm"] = "html",
        [".vue"] = "html",
        [".css"] = "css",
        [".scss"] = "scss",
        [".sass"] = "scss",
        [".less"] = "less",
        [".json"] = "json",
        [".xml"] = "xml",
        [".yaml"] = "yaml",
        [".yml"] = "yaml",
        [".ini"] = "ini",
        [".toml"] = "ini",
        [".gql"] = "graphql",
        [".graphql"] = "graphql",
        [".diff"] = "diff",
        [".patch"] = "diff",
        [".sh"] = "shell",
        [".bash"] = "shell",
        [".ps1"] = "shell",
        [".zsh"] = "shell"
    };

    public static string Normalize(string? language)
    {
        var raw = (language ?? "").Trim();
        if (raw.Length == 0)
        {
            return "text";
        }

        var lower = raw.ToLowerInvariant();
        lower = lower switch
        {
            "auto" => "text",
            "c#" or "cs" => "csharp",
            "c++" or "cxx" => "cpp",
            "js" or "node" or "jsx" => "javascript",
            "ts" or "tsx" => "typescript",
            "py" => "python",
            "golang" => "go",
            "rs" => "rust",
            "kt" or "kts" => "kotlin",
            "rb" => "ruby",
            "objc" or "objective-c" => "objectivec",
            "vb" or "vb.net" => "vbnet",
            "pl" => "perl",
            "yml" => "yaml",
            "toml" or "conf" or "env" => "ini",
            "md" => "markdown",
            "gql" => "graphql",
            "sass" => "scss",
            "make" => "makefile",
            "patch" => "diff",
            "sh" or "bash" or "zsh" or "ps1" or "powershell" => "shell",
            "plaintext" or "plain" or "txt" => "text",
            "htm" or "vue" => "html",
            _ => lower
        };

        if (ChoiceMap.TryGetValue(lower, out var known))
        {
            return known.Value;
        }

        return CustomLanguagePattern.IsMatch(raw) ? raw : "text";
    }

    public static string Label(string? language)
    {
        var normalized = Normalize(language);
        return ChoiceMap.TryGetValue(normalized, out var known) ? known.Label : normalized;
    }

    public static string HighlightName(string? language)
    {
        var normalized = Normalize(language);
        return ChoiceMap.TryGetValue(normalized, out var known) ? known.Highlight : "plaintext";
    }

    public static string FromFileName(string? fileName)
    {
        var extension = Path.GetExtension(fileName ?? "");
        return ExtensionToLanguage.TryGetValue(extension, out var language) ? language : "text";
    }

    public static int CountLines(string? code)
    {
        var text = NormalizeNewLines(code);
        return text.Length == 0 ? 0 : text.Split('\n').Length;
    }

    public static string Preview(string? code, int limit)
    {
        var text = NormalizeNewLines(code);
        if (text.Length == 0)
        {
            return "";
        }

        var lines = text.Split('\n');
        return lines.Length <= limit ? text : string.Join('\n', lines.Take(limit));
    }

    public static string NormalizeNewLines(string? code)
    {
        var text = (code ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        return text.EndsWith('\n') ? text[..^1] : text;
    }
}

/// <summary>
/// 论坛帖子与回复内容的 Markdown 安全渲染及代码块折叠格式化器
/// </summary>
public static class ForumContentFormatter
{
    private static readonly Regex HeadingPattern = new(@"^(#{1,4})\s+(.+?)\s*#*$", RegexOptions.Compiled);
    private static readonly Regex HorizontalRulePattern = new(@"^(\*{3,}|-{3,}|_{3,})\s*$", RegexOptions.Compiled);
    private static readonly Regex UnorderedListPattern = new(@"^[-*+]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex TaskListPattern = new(@"^\[( |x|X)\]\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex OrderedListPattern = new(@"^\d+\.\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex TableDividerPattern = new(@"^\s*\|?[\s:-]+\|[\s|:-]*$", RegexOptions.Compiled);
    private static readonly Regex InlineCodePattern = new(@"`([^`\r\n]+)`", RegexOptions.Compiled);
    private static readonly Regex LinkPattern = new(@"\[([^\]]+)\]\(([^)\s]+)\)", RegexOptions.Compiled);
    private static readonly Regex BoldPattern = new(@"\*\*([^\r\n*]+?)\*\*", RegexOptions.Compiled);
    private static readonly Regex StrikePattern = new(@"~~([^\r\n~]+?)~~", RegexOptions.Compiled);
    private static readonly Regex ItalicPattern = new(@"(?<!\*)\*([^\r\n*]+?)\*(?!\*)", RegexOptions.Compiled);

    public static string AppendCodeBlocks(string? body, IEnumerable<string?>? languages, IEnumerable<string?>? contents)
    {
        var baseBody = (body ?? "").TrimEnd();
        if (contents is null)
        {
            return baseBody.Trim();
        }

        var langList = languages?.ToList() ?? [];
        var contentList = contents.ToList();
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(baseBody))
        {
            builder.Append(baseBody);
        }

        for (var i = 0; i < contentList.Count; i++)
        {
            var rawCode = CodeLanguages.NormalizeNewLines(contentList[i]);
            if (string.IsNullOrWhiteSpace(rawCode))
            {
                continue;
            }

            var safeLang = CodeLanguages.Normalize(i < langList.Count ? langList[i] : "text");
            if (builder.Length > 0)
            {
                builder.Append("\n\n");
            }

            builder.Append("```");
            builder.Append(safeLang);
            builder.Append('\n');
            builder.Append(rawCode);
            builder.Append("\n```");
        }

        return builder.ToString().Trim();
    }

    public static IHtmlContent RenderBody(string? body)
        => new HtmlString(RenderBodyHtml(body));

    public static string RenderBodyHtml(string? body)
    {
        var builder = new StringBuilder();
        builder.Append("<div class=\"forum-body\">");
        foreach (var block in Parse(body ?? ""))
        {
            if (block.IsCode)
            {
                builder.Append(RenderCodeBlockHtml(block.Language, block.Text, null));
            }
            else if (!string.IsNullOrWhiteSpace(block.Text))
            {
                builder.Append("<div class=\"forum-text forum-markdown\">");
                builder.Append(RenderMarkdownHtml(block.Text));
                builder.Append("</div>");
            }
        }

        builder.Append("</div>");
        return builder.ToString();
    }

    public static string RenderMarkdownHtml(string? markdown)
    {
        var normalized = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var builder = new StringBuilder();
        var i = 0;

        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            var trimmed = line.Trim();
            if (HorizontalRulePattern.IsMatch(trimmed))
            {
                builder.Append("<hr />");
                i++;
                continue;
            }

            var heading = HeadingPattern.Match(line);
            if (heading.Success)
            {
                var level = Math.Clamp(heading.Groups[1].Value.Length, 1, 4);
                builder.Append($"<h{level}>");
                builder.Append(RenderInlineMarkdown(heading.Groups[2].Value));
                builder.Append($"</h{level}>");
                i++;
                continue;
            }

            if (line.StartsWith('>'))
            {
                var quoteLines = new List<string>();
                while (i < lines.Length && lines[i].StartsWith('>'))
                {
                    var content = lines[i][1..];
                    if (content.StartsWith(' '))
                    {
                        content = content[1..];
                    }

                    quoteLines.Add(RenderInlineMarkdown(content));
                    i++;
                }

                builder.Append("<blockquote>");
                builder.Append(string.Join("<br />", quoteLines));
                builder.Append("</blockquote>");
                continue;
            }

            if (UnorderedListPattern.IsMatch(line))
            {
                builder.Append("<ul>");
                while (i < lines.Length)
                {
                    var match = UnorderedListPattern.Match(lines[i]);
                    if (!match.Success)
                    {
                        break;
                    }

                    var itemText = match.Groups[1].Value;
                    var taskMatch = TaskListPattern.Match(itemText);
                    if (taskMatch.Success)
                    {
                        var isChecked = string.Equals(taskMatch.Groups[1].Value, "x", StringComparison.OrdinalIgnoreCase);
                        builder.Append("<li class=\"md-task-item\"><span class=\"md-task-box\" aria-hidden=\"true\">");
                        builder.Append(isChecked ? "☑" : "☐");
                        builder.Append("</span><span>");
                        builder.Append(RenderInlineMarkdown(taskMatch.Groups[2].Value));
                        builder.Append("</span></li>");
                    }
                    else
                    {
                        builder.Append("<li>");
                        builder.Append(RenderInlineMarkdown(itemText));
                        builder.Append("</li>");
                    }

                    i++;
                }

                builder.Append("</ul>");
                continue;
            }

            if (OrderedListPattern.IsMatch(line))
            {
                builder.Append("<ol>");
                while (i < lines.Length)
                {
                    var match = OrderedListPattern.Match(lines[i]);
                    if (!match.Success)
                    {
                        break;
                    }

                    builder.Append("<li>");
                    builder.Append(RenderInlineMarkdown(match.Groups[1].Value));
                    builder.Append("</li>");
                    i++;
                }

                builder.Append("</ol>");
                continue;
            }

            if (line.Contains('|') && i + 1 < lines.Length && TableDividerPattern.IsMatch(lines[i + 1]))
            {
                var headers = SplitTableRow(line);
                i += 2;
                builder.Append("<div class=\"md-table-wrap\"><table><thead><tr>");
                foreach (var cell in headers)
                {
                    builder.Append("<th>");
                    builder.Append(RenderInlineMarkdown(cell));
                    builder.Append("</th>");
                }

                builder.Append("</tr></thead><tbody>");
                while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains('|'))
                {
                    var rowCells = SplitTableRow(lines[i]);
                    builder.Append("<tr>");
                    for (var c = 0; c < headers.Count; c++)
                    {
                        builder.Append("<td>");
                        builder.Append(RenderInlineMarkdown(c < rowCells.Count ? rowCells[c] : ""));
                        builder.Append("</td>");
                    }

                    builder.Append("</tr>");
                    i++;
                }

                builder.Append("</tbody></table></div>");
                continue;
            }

            var paragraphLines = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && !IsBlockStart(lines, i))
            {
                paragraphLines.Add(RenderInlineMarkdown(lines[i]));
                i++;
            }

            if (paragraphLines.Count > 0)
            {
                builder.Append("<p>");
                builder.Append(string.Join("<br />", paragraphLines));
                builder.Append("</p>");
            }
        }

        return builder.ToString();
    }

    private static bool IsBlockStart(string[] lines, int index)
    {
        var line = lines[index];
        var trimmed = line.Trim();
        return HorizontalRulePattern.IsMatch(trimmed)
            || HeadingPattern.IsMatch(line)
            || line.StartsWith('>')
            || UnorderedListPattern.IsMatch(line)
            || OrderedListPattern.IsMatch(line)
            || (line.Contains('|') && index + 1 < lines.Length && TableDividerPattern.IsMatch(lines[index + 1]));
    }

    private static List<string> SplitTableRow(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.EndsWith('|'))
        {
            trimmed = trimmed[..^1];
        }

        return trimmed.Split('|').Select(cell => cell.Trim()).ToList();
    }

    private static string RenderInlineMarkdown(string raw)
    {
        var tokens = new List<string>();
        var escaped = WebUtility.HtmlEncode(raw);

        escaped = InlineCodePattern.Replace(escaped, match =>
        {
            var idx = tokens.Count;
            tokens.Add($"<code class=\"md-inline\">{match.Groups[1].Value}</code>");
            return $"\u0000MDTOKEN{idx}\u0000";
        });

        escaped = LinkPattern.Replace(escaped, match =>
        {
            var label = match.Groups[1].Value;
            var href = WebUtility.HtmlDecode(match.Groups[2].Value).Trim();
            if (!IsSafeUrl(href))
            {
                return match.Value;
            }

            var idx = tokens.Count;
            var external = href.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            var attrs = external ? " target=\"_blank\" rel=\"noopener noreferrer\"" : "";
            tokens.Add($"<a href=\"{WebUtility.HtmlEncode(href)}\"{attrs}>{label}</a>");
            return $"\u0000MDTOKEN{idx}\u0000";
        });

        escaped = BoldPattern.Replace(escaped, "<strong>$1</strong>");
        escaped = StrikePattern.Replace(escaped, "<del>$1</del>");
        escaped = ItalicPattern.Replace(escaped, "<em>$1</em>");

        for (var idx = tokens.Count - 1; idx >= 0; idx--)
        {
            escaped = escaped.Replace($"\u0000MDTOKEN{idx}\u0000", tokens[idx], StringComparison.Ordinal);
        }

        return escaped;
    }

    private static bool IsSafeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (url.StartsWith("/", StringComparison.Ordinal) && !url.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public static IHtmlContent RenderCodeBlock(string? language, string? code, string? fileName, string? downloadUrl = null, long? fileSize = null)
        => new HtmlString(RenderCodeBlockHtml(language, code, fileName, downloadUrl, fileSize));

    public static IHtmlContent RenderStoredSource(
        string webRootPath,
        string fileName,
        string storedPath,
        long fileSize,
        string displayKind,
        string? language,
        string downloadUrl)
    {
        if (TryReadInlineSource(webRootPath, storedPath, fileSize, displayKind, out var text))
        {
            return RenderCodeBlock(language, text, fileName, downloadUrl, fileSize);
        }

        return new HtmlString(RenderDownloadCard(fileName, fileSize, downloadUrl));
    }

    private static string FormatByteSize(long fileSize)
        => fileSize < 1024
            ? $"{fileSize} B"
            : fileSize < 1024 * 1024
                ? $"{fileSize / 1024d:0.#} KB"
                : $"{fileSize / 1024d / 1024d:0.#} MB";

    private static string RenderDownloadCard(string fileName, long fileSize, string downloadUrl)
    {
        var extension = Path.GetExtension(fileName).Trim('.').ToUpperInvariant();
        var badge = string.IsNullOrWhiteSpace(extension) ? "FILE" : extension[..Math.Min(extension.Length, 4)];
        var size = FormatByteSize(fileSize);
        return $"""
<a class="file-card" href="{WebUtility.HtmlEncode(downloadUrl)}">
<span class="file-thumb">{WebUtility.HtmlEncode(badge)}</span>
<span class="file-info"><strong>{WebUtility.HtmlEncode(fileName)}</strong><em>附件 · {WebUtility.HtmlEncode(size)}</em></span>
<span class="file-download">下载</span>
</a>
""";
    }

    public static string RenderCodeBlockHtml(string? language, string? code, string? fileName, string? downloadUrl = null, long? fileSize = null)
    {
        var safeLanguage = CodeLanguages.Normalize(language);
        var langLabel = CodeLanguages.Label(safeLanguage);
        var highlight = CodeLanguages.HighlightName(safeLanguage);
        var fullText = CodeLanguages.NormalizeNewLines(code);
        var lineCount = CodeLanguages.CountLines(fullText);
        var collapsed = lineCount > CodeLanguages.PreviewLineLimit;
        var visible = collapsed ? CodeLanguages.Preview(fullText, CodeLanguages.PreviewLineLimit) : fullText;
        var visibleLineCount = collapsed ? Math.Min(lineCount, CodeLanguages.PreviewLineLimit) : lineCount;
        var hiddenLineCount = Math.Max(0, lineCount - visibleLineCount);
        var lineNumbers = visibleLineCount > 0
            ? string.Join('\n', Enumerable.Range(1, visibleLineCount))
            : "";
        var cleanFileName = string.IsNullOrWhiteSpace(fileName) ? null : Path.GetFileName(fileName);
        var sizeLabel = fileSize is > 0 ? FormatByteSize(fileSize.Value) : null;
        var hasDownload = !string.IsNullOrWhiteSpace(downloadUrl);
        var showFullscreen = collapsed || cleanFileName is not null;

        var builder = new StringBuilder();
        builder.Append("<pre class=\"code-block\" data-code-block data-highlight=\"");
        builder.Append(highlight);
        builder.Append("\" data-lang-label=\"");
        builder.Append(WebUtility.HtmlEncode(langLabel));
        builder.Append("\" data-preview-lines=\"");
        builder.Append(CodeLanguages.PreviewLineLimit);
        builder.Append("\" data-total-lines=\"");
        builder.Append(lineCount);
        builder.Append('"');
        if (cleanFileName is not null)
        {
            builder.Append(" data-file-name=\"");
            builder.Append(WebUtility.HtmlEncode(cleanFileName));
            builder.Append('"');
        }
        if (hasDownload)
        {
            builder.Append(" data-download-url=\"");
            builder.Append(WebUtility.HtmlEncode(downloadUrl));
            builder.Append('"');
        }
        if (sizeLabel is not null)
        {
            builder.Append(" data-file-size=\"");
            builder.Append(WebUtility.HtmlEncode(sizeLabel));
            builder.Append('"');
        }
        if (collapsed)
        {
            builder.Append(" data-collapsed=\"true\"");
        }

        builder.Append("><div class=\"code-block-bar\"><span class=\"code-block-lang\">");
        builder.Append(WebUtility.HtmlEncode(langLabel));
        builder.Append("</span>");
        if (cleanFileName is not null)
        {
            builder.Append("<span class=\"code-block-file\">");
            builder.Append(WebUtility.HtmlEncode(cleanFileName));
            builder.Append("</span>");
        }

        builder.Append("<span class=\"code-block-lines\" data-code-line-count>共 ");
        builder.Append(lineCount);
        builder.Append(" 行");
        if (sizeLabel is not null)
        {
            builder.Append(" · ");
            builder.Append(WebUtility.HtmlEncode(sizeLabel));
        }

        builder.Append("</span><span class=\"code-block-actions\">");
        if (hasDownload)
        {
            builder.Append("<a class=\"code-action-link\" href=\"");
            builder.Append(WebUtility.HtmlEncode(downloadUrl));
            builder.Append("\">下载</a>");
        }
        if (showFullscreen)
        {
            builder.Append("<button type=\"button\" data-code-fullscreen>全屏阅读</button>");
        }

        builder.Append("<button type=\"button\" data-copy-code>复制</button></span></div><div class=\"code-block-body\"><span class=\"code-line-numbers\" aria-hidden=\"true\" data-code-lines>");
        builder.Append(lineNumbers);
        builder.Append("</span><code class=\"hljs language-");
        builder.Append(highlight);
        builder.Append("\">");
        builder.Append(WebUtility.HtmlEncode(visible));
        builder.Append("</code></div>");
        if (collapsed)
        {
            builder.Append("<button type=\"button\" class=\"code-block-expand-bar\" data-code-toggle>展开剩余 ");
            builder.Append(hiddenLineCount);
            builder.Append(" 行（共 ");
            builder.Append(lineCount);
            builder.Append(" 行）</button>");
        }

        builder.Append("<textarea hidden readonly tabindex=\"-1\" data-code-source>");
        builder.Append(WebUtility.HtmlEncode(fullText));
        builder.Append("</textarea></pre>");
        return builder.ToString();
    }

    public static bool TryReadInlineSource(string webRootPath, string? storedPath, long fileSize, string? displayKind, out string text)
    {
        text = "";
        if (!SourceFilePolicy.CanInline(displayKind, fileSize) || string.IsNullOrWhiteSpace(storedPath))
        {
            return false;
        }

        var uploadsRoot = Path.GetFullPath(Path.Combine(webRootPath, "uploads"));
        var relativePath = storedPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
        var filePath = Path.GetFullPath(Path.Combine(webRootPath, relativePath));
        if (!filePath.StartsWith(uploadsRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(filePath))
        {
            return false;
        }

        var info = new FileInfo(filePath);
        if (info.Length <= 0 || info.Length > SourceFilePolicy.InlineByteLimit)
        {
            return false;
        }

        var bytes = File.ReadAllBytes(filePath);
        if (!SourceFilePolicy.IsUtf8Text(bytes))
        {
            return false;
        }

        text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        return true;
    }

    private static IEnumerable<BodyBlock> Parse(string body)
    {
        var index = 0;
        while (index < body.Length)
        {
            var fence = body.IndexOf("```", index, StringComparison.Ordinal);
            if (fence < 0)
            {
                yield return BodyBlock.Plain(body[index..]);
                yield break;
            }

            if (fence > index)
            {
                yield return BodyBlock.Plain(body[index..fence]);
            }

            var languageEnd = body.IndexOf('\n', fence + 3);
            if (languageEnd < 0)
            {
                yield return BodyBlock.Plain(body[fence..]);
                yield break;
            }

            var language = body[(fence + 3)..languageEnd].Trim();
            var contentStart = languageEnd + 1;
            var close = FindClosingFence(body, contentStart);
            if (close < 0)
            {
                yield return BodyBlock.Fenced(language, body[contentStart..]);
                yield break;
            }

            var code = body[contentStart..close];
            if (code.EndsWith('\n'))
            {
                code = code[..^1];
            }

            yield return BodyBlock.Fenced(language, code);
            index = close + 3;
            if (index < body.Length && body[index] == '\r')
            {
                index++;
            }

            if (index < body.Length && body[index] == '\n')
            {
                index++;
            }
        }
    }

    private static int FindClosingFence(string body, int start)
    {
        var lineStart = start;
        while (lineStart <= body.Length)
        {
            var next = body.IndexOf('\n', lineStart);
            var lineEnd = next < 0 ? body.Length : next;
            var line = body[lineStart..lineEnd].TrimEnd('\r');
            if (line == "```")
            {
                return lineStart;
            }

            if (next < 0)
            {
                return -1;
            }

            lineStart = next + 1;
        }

        return -1;
    }

    private readonly record struct BodyBlock(bool IsCode, string Language, string Text)
    {
        public static BodyBlock Plain(string text) => new(false, "", text);
        public static BodyBlock Fenced(string language, string text) => new(true, language, text);
    }
}
