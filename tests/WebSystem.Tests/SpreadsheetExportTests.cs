using System.Reflection;
using System.Text;
using WebSystem.Services;

namespace WebSystem.Tests;

public sealed class SpreadsheetExportTests
{
    [Fact]
    public void WorkbookJsonExportIncludesEverySheet()
    {
        const string workbookJson = """
[
  {
    "name": "First",
    "celldata": [
      { "r": 0, "c": 0, "v": { "m": "first value" } }
    ]
  },
  {
    "name": "Second",
    "celldata": [
      { "r": 0, "c": 0, "v": { "m": "second value" } }
    ]
  }
]
""";

        var method = typeof(WorkspaceService).GetMethod(
            "TryExportWorkbookJson",
            BindingFlags.Static | BindingFlags.NonPublic);

        Assert.NotNull(method);
        var bytes = Assert.IsType<byte[]>(method.Invoke(null, [workbookJson]));
        var xml = Encoding.UTF8.GetString(bytes);

        Assert.Contains("<Worksheet ss:Name=\"First\">", xml);
        Assert.Contains("<Worksheet ss:Name=\"Second\">", xml);
        Assert.Contains("first value", xml);
        Assert.Contains("second value", xml);
    }

    [Fact]
    public void WorkbookJsonExportPreservesCellStyles()
    {
        const string workbookJson = """
[
  {
    "name": "Styled",
    "celldata": [
      {
        "r": 0,
        "c": 0,
        "v": {
          "m": "styled value",
          "bg": "#ffe599",
          "fc": "#cc0000",
          "bl": 1,
          "it": 1,
          "fs": 14,
          "ht": 0,
          "vt": 0
        }
      }
    ]
  }
]
""";

        var xml = ExportWorkbookXml(workbookJson);

        Assert.Contains("<Styles>", xml);
        Assert.Contains("ss:StyleID=\"s1\"", xml);
        Assert.Contains("<Interior ss:Color=\"#FFE599\" ss:Pattern=\"Solid\" />", xml);
        Assert.Contains("<Font ss:Color=\"#CC0000\" ss:Bold=\"1\" ss:Italic=\"1\" ss:Size=\"14\"", xml);
        Assert.Contains("<Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\" />", xml);
        Assert.Contains("styled value", xml);
    }

    [Fact]
    public void WorkbookJsonExportKeepsTextNumbersFormulasAndUtf8()
    {
        const string workbookJson = """
[
  {
    "name": "数据",
    "celldata": [
      { "r": 0, "c": 0, "v": { "m": "进度", "v": "进度" } },
      { "r": 0, "c": 1, "v": { "v": 12.5, "m": "12.5" } },
      { "r": 1, "c": 1, "v": { "v": 12.5, "m": "12.5", "f": "SUM(B1)" } }
    ]
  }
]
""";

        var method = typeof(WorkspaceService).GetMethod(
            "TryExportWorkbookJson",
            BindingFlags.Static | BindingFlags.NonPublic);
        var bytes = Assert.IsType<byte[]>(method!.Invoke(null, [workbookJson]));
        var xml = Encoding.UTF8.GetString(bytes);

        Assert.Equal(0xEF, bytes[0]);
        Assert.Contains("encoding=\"UTF-8\"", xml);
        Assert.Contains(">进度<", xml);
        Assert.DoesNotContain("&#x22;进度", xml);
        Assert.Contains("ss:Type=\"Number\">12.5<", xml);
        Assert.Contains("ss:Formula=\"=SUM(B1)\"", xml);
    }

    [Fact]
    public void WorkbookJsonExportPreservesInlineRichTextAndSkipsBadCoordinates()
    {
        const string workbookJson = """
[
  {
    "name": "富文本与容错",
    "celldata": [
      { "r": "bad", "c": 0, "v": { "m": "ignored" } },
      { "r": -1, "c": 0, "v": { "m": "ignored2" } },
      {
        "r": 0,
        "c": 0,
        "v": {
          "ct": {
            "t": "inlineStr",
            "s": [
              { "v": "第一行\r\n" },
              { "v": "第二行" }
            ]
          }
        }
      }
    ]
  }
]
""";

        var xml = ExportWorkbookXml(workbookJson);

        Assert.Contains("第一行&#xA;第二行", xml);
        Assert.DoesNotContain("ignored", xml);
    }

    [Fact]
    public void SpreadsheetReviewFixesStayInTheExistingClient()
    {
        var scripts = ReadRepoFile("source", "wwwroot", "js", "site.js");
        var page = ReadRepoFile("source", "Pages", "Document.cshtml");
        var service = ReadRepoFile("source", "Services", "WorkspaceService.cs");

        Assert.Contains("const targetSheet = currentSheets[position];", scripts);
        Assert.Contains("/ws/documents/${documentId}", scripts);
        Assert.Contains("leavingDocument", scripts);
        Assert.Contains("协作通道已恢复", scripts);
        Assert.Contains("name=\"managedUserIds\"", page);
        Assert.Contains("name=\"editorUserIds\"", page);
        Assert.Contains("SyncDocumentEditorsAsync", service);
        Assert.Contains("d.CreatedBy = @UserId", service);
        Assert.DoesNotContain("window.luckysheet.destroy?.();", scripts);
    }

    [Fact]
    public void ExportEndpointUsesDocumentTitleForDownloadName()
    {
        var program = ReadRepoFile("source", "Program.cs");

        Assert.Contains("GetDocumentTitleAsync(id)", program);
        Assert.Contains("SanitizeDownloadFileName", program);
        Assert.DoesNotContain("$\"document-{id}.xls\"", program);
    }

    private static string ExportWorkbookXml(string workbookJson)
    {
        var method = typeof(WorkspaceService).GetMethod(
            "TryExportWorkbookJson",
            BindingFlags.Static | BindingFlags.NonPublic);

        Assert.NotNull(method);
        var bytes = Assert.IsType<byte[]>(method.Invoke(null, [workbookJson]));
        return Encoding.UTF8.GetString(bytes);
    }

    private static string ReadRepoFile(params string[] segments)
        => File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(segments)), Encoding.UTF8);

    private static string RepoRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
