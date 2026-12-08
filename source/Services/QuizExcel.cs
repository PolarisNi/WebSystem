using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace WebSystem.Services;

public sealed record QuizSheetRow(int RowNumber, IReadOnlyDictionary<string, string> Cells);

/// <summary>
/// 答题 Excel 模板生成与题目表格解析器
/// </summary>
public static class QuizExcel
{
    public static readonly string[] Headers =
    [
        "题目编号", "模块", "题型", "题干",
        "选项A", "选项B", "选项C", "选项D", "选项E", "选项F",
        "答案", "分值", "解析", "配图"
    ];

    public static byte[] BuildTemplate()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var sheets = workbook.Workbook.AppendChild(new Sheets());
            AddSheet(workbook, sheets, "题目", 1, sheet =>
            {
                var row = new Row { RowIndex = 1 };
                for (var index = 0; index < Headers.Length; index++)
                {
                    row.Append(InlineCell(Headers[index], ColumnName(index + 1) + "1"));
                }

                sheet.Append(row);
            });
            AddSheet(workbook, sheets, "说明", 2, sheet =>
            {
                string[] notes =
                [
                    "第 1 行是表头，从第 2 行开始填写。空行会跳过。",
                    "模块只填：视觉算法、编程语言、硬件知识。不能新增模块。",
                    "题型只填：单选、多选、判断。",
                    "单选只能有一个答案。多选须与标准答案完全一致才得分。判断填正确或错误。",
                    "答案示例：A，或 A,C。判断题也可填 A / B。",
                    "分值须为正整数。解析可留空。",
                    "配图可留空。若填写文件名，请和本题一起上传同名图片。填“无”表示这道题不配图。",
                    "管理员：有题目编号则更新该题，没有则新增。不会删除本次文件里没出现的旧题。",
                    "普通用户：只能新增。已有题目编号不能用来修改已上架或他人的题目。提交后待审核，通过前不出卷。"
                ];
                uint number = 1;
                foreach (var note in notes)
                {
                    var row = new Row { RowIndex = number };
                    row.Append(InlineCell(note, "A" + number));
                    sheet.Append(row);
                    number++;
                }
            });
            workbook.Workbook.Save();
        }

        return stream.ToArray();
    }

    public static IReadOnlyList<QuizSheetRow> Read(Stream stream)
    {
        using var document = SpreadsheetDocument.Open(stream, false);
        var workbook = document.WorkbookPart ?? throw new QuizException("Excel 无法读取。");
        var sheets = workbook.Workbook.Sheets?.Elements<Sheet>().ToList() ?? [];
        var sheet = sheets.FirstOrDefault(item => item.Name?.Value == "题目") ?? sheets.FirstOrDefault()
            ?? throw new QuizException("Excel 里没有工作表。");
        var part = (WorksheetPart)workbook.GetPartById(sheet.Id!);
        var shared = workbook.SharedStringTablePart?.SharedStringTable;
        var rows = part.Worksheet.GetFirstChild<SheetData>()?.Elements<Row>().ToList() ?? [];
        if (rows.Count == 0)
        {
            throw new QuizException("Excel 是空的。");
        }

        var headerMap = new Dictionary<int, string>();
        foreach (var cell in rows[0].Elements<Cell>())
        {
            var text = CellText(cell, shared).Trim();
            if (text.Length > 0)
            {
                headerMap[ColumnIndex(cell.CellReference?.Value)] = text;
            }
        }

        if (!headerMap.Values.Contains("题干"))
        {
            throw new QuizException("找不到表头“题干”。请使用站点提供的模板。");
        }

        var result = new List<QuizSheetRow>();
        foreach (var row in rows.Skip(1))
        {
            var cells = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var cell in row.Elements<Cell>())
            {
                var column = ColumnIndex(cell.CellReference?.Value);
                if (!headerMap.TryGetValue(column, out var header))
                {
                    continue;
                }

                cells[header] = CellText(cell, shared).Trim();
            }

            if (cells.Values.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var number = row.RowIndex?.Value is uint index && index > 0
                ? (int)index
                : result.Count + 2;
            result.Add(new QuizSheetRow(number, cells));
        }

        return result;
    }

    public static bool TryParse(IReadOnlyDictionary<string, string> cells, out QuizDraft? draft, out string? error)
    {
        draft = null;
        error = null;
        string Cell(string name) => cells.TryGetValue(name, out var value) ? value.Trim() : "";

        var stem = Cell("题干");
        if (stem.Length == 0)
        {
            error = "题干不能为空";
            return false;
        }

        if (stem.Length > 4000)
        {
            error = "题干过长";
            return false;
        }

        var module = QuizRules.ModuleCodeFor(Cell("模块"));
        if (module is null)
        {
            error = "模块须为视觉算法、编程语言或硬件知识";
            return false;
        }

        var type = QuizRules.QuestionTypeFor(Cell("题型"));
        if (type is null)
        {
            error = "题型须为单选、多选或判断";
            return false;
        }

        var scoreText = Cell("分值");
        if (!int.TryParse(scoreText, out var score))
        {
            if (decimal.TryParse(scoreText, out var number) && number == decimal.Truncate(number))
            {
                score = (int)number;
            }
            else
            {
                error = "分值须为正数";
                return false;
            }
        }

        if (score <= 0 || score > 100)
        {
            error = "分值须为正数";
            return false;
        }

        var explanation = Cell("解析");
        if (explanation.Length > 4000)
        {
            error = "解析过长";
            return false;
        }

        var options = new List<QuizOptionDraft>();
        foreach (var key in new[] { "A", "B", "C", "D", "E", "F" })
        {
            var body = Cell("选项" + key);
            if (body.Length == 0)
            {
                continue;
            }

            if (body.Length > 1000)
            {
                error = "选项" + key + "过长";
                return false;
            }

            options.Add(new QuizOptionDraft(key, body, false));
        }

        if (type == "judge" && options.Count == 0)
        {
            options.Add(new QuizOptionDraft("A", "正确", false));
            options.Add(new QuizOptionDraft("B", "错误", false));
        }

        if (options.Count < 2)
        {
            error = "至少需要两个选项";
            return false;
        }

        var answers = QuizRules.NormalizeKeys([Cell("答案")]);
        if (answers.Count == 0)
        {
            error = "答案不能为空";
            return false;
        }

        if (answers.Any(key => options.All(option => option.Key != key)))
        {
            error = "答案与选项不匹配";
            return false;
        }

        if (type == "single" && answers.Count != 1)
        {
            error = "单选只能有一个正确答案";
            return false;
        }

        if (type == "judge" && (answers.Count != 1 || answers.Any(key => key is not ("A" or "B"))))
        {
            error = "判断题答案须为正确或错误";
            return false;
        }

        options = options.Select(option => option with { IsCorrect = answers.Contains(option.Key) }).ToList();
        var imageCell = Cell("配图");
        var clearImage = imageCell is "无" or "无配图" or "无图" or "-" or "—" or "N/A" or "n/a";
        string? imageName = null;
        if (!clearImage && imageCell.Length > 0)
        {
            imageName = Path.GetFileName(imageCell.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(imageName) || imageName is "." or "..")
            {
                error = "配图文件名无效";
                return false;
            }
        }

        var code = Cell("题目编号");
        draft = new QuizDraft(
            code.Length == 0 ? null : code,
            module,
            type,
            stem,
            score,
            explanation,
            imageName,
            clearImage,
            options);
        return true;
    }

    private static void AddSheet(WorkbookPart workbook, Sheets sheets, string name, uint id, Action<SheetData> fill)
    {
        var part = workbook.AddNewPart<WorksheetPart>();
        var data = new SheetData();
        fill(data);
        part.Worksheet = new Worksheet(data);
        part.Worksheet.Save();
        sheets.Append(new Sheet
        {
            Id = workbook.GetIdOfPart(part),
            SheetId = id,
            Name = name
        });
    }

    private static Cell InlineCell(string text, string reference) => new()
    {
        CellReference = reference,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(text))
    };

    private static string CellText(Cell cell, SharedStringTable? shared)
    {
        var kind = cell.DataType?.Value;
        if (kind == CellValues.SharedString && int.TryParse(cell.CellValue?.InnerText, out var index) && shared is not null)
        {
            return shared.ElementAt(index).InnerText ?? "";
        }

        if (kind == CellValues.InlineString)
        {
            return cell.InlineString?.InnerText ?? "";
        }

        if (kind == CellValues.Boolean)
        {
            return cell.CellValue?.InnerText == "1" ? "TRUE" : "FALSE";
        }

        return cell.CellValue?.InnerText ?? "";
    }

    private static int ColumnIndex(string? reference)
    {
        var index = 0;
        foreach (var character in reference ?? "")
        {
            if (!char.IsLetter(character))
            {
                break;
            }

            index = (index * 26) + (char.ToUpperInvariant(character) - 'A' + 1);
        }

        return index;
    }

    private static string ColumnName(int index)
    {
        var name = "";
        while (index > 0)
        {
            index--;
            name = (char)('A' + (index % 26)) + name;
            index /= 26;
        }

        return name;
    }
}
