using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace CopilotInsights.Infrastructure;

/// <summary>The look of a cell in a workbook <see cref="Xlsx"/> writes: one of a few fixed styles.</summary>
public enum XlsxStyle
{
    Plain = 0, Bold, Title, Muted, Count, Date, Wrap, BoldWrap, HeadDark, SubHead, Label, RowA, RowB, Header, MutedWrap,
}

/// <summary>One sheet: its cells by row and column (both from 1), and how it is laid out.</summary>
public sealed class XlsxSheet(string name)
{
    public string Name { get; } = name;
    readonly SortedDictionary<int, SortedDictionary<int, (object? Value, XlsxStyle Style)>> _rows = [];

    /// <summary>Column widths in characters, by column.</summary>
    public Dictionary<int, double> Widths { get; } = [];

    /// <summary>Row heights in points, by row.</summary>
    public Dictionary<int, double> Heights { get; } = [];

    /// <summary>Ranges shown as one cell ("C5:D5").</summary>
    public List<string> Merges { get; } = [];

    /// <summary>The first row and column that scroll: (2, 2) keeps the first row and column in view; null for none.</summary>
    public (int Row, int Col)? Freeze { get; set; }

    public bool GridLines { get; set; } = true;

    /// <summary>A value (text, a whole number, a decimal or a date; null leaves the cell empty but styled) in a style.</summary>
    public XlsxSheet Set(int row, int col, object? value, XlsxStyle style = XlsxStyle.Plain)
    {
        if (row < 1 || col < 1 || col > 16384 || row > 1048576) throw new ArgumentOutOfRangeException(nameof(row), "A cell is outside the sheet.");
        if (!_rows.TryGetValue(row, out var cells)) _rows[row] = cells = [];
        cells[col] = (value, style);
        return this;
    }

    internal IEnumerable<KeyValuePair<int, SortedDictionary<int, (object? Value, XlsxStyle Style)>>> Rows => _rows;
}

/// <summary>
/// A minimal Excel workbook (.xlsx), written with System.IO.Compression alone: the dashboard takes no spreadsheet
/// library. SpreadsheetML parts only: content types, the package and workbook relationships, the workbook, a styles part
/// (fonts, fills, borders, a date and a count format), one worksheet per sheet with inline strings, and the core
/// document properties. No formulas, charts or shared strings. Pure, for the tests.
/// </summary>
public static class Xlsx
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static byte[] Write(IReadOnlyList<XlsxSheet> sheets, string? title = null, DateTime? createdUtc = null)
    {
        if (sheets.Count == 0) throw new ArgumentException("A workbook needs a sheet.", nameof(sheets));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sheets)
            if (s.Name.Length is 0 or > 31 || s.Name.IndexOfAny(['\\', '/', '?', '*', '[', ']', ':']) >= 0 || !names.Add(s.Name))
                throw new ArgumentException($"\"{s.Name}\" cannot name a sheet.", nameof(sheets));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "[Content_Types].xml", ContentTypes(sheets.Count));
            Part(zip, "_rels/.rels",
                $"<Relationships xmlns=\"{PkgRel}\">" +
                $"<Relationship Id=\"rId1\" Type=\"{Rel}/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
                $"<Relationship Id=\"rId3\" Type=\"{Rel}/extended-properties\" Target=\"docProps/app.xml\"/></Relationships>");
            var created = (createdUtc ?? DateTime.UtcNow).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            Part(zip, "docProps/core.xml",
                "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" " +
                "xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
                (title is null ? "" : $"<dc:title>{X(title)}</dc:title>") + "<dc:creator>AI Insights</dc:creator>" +
                $"<dcterms:created xsi:type=\"dcterms:W3CDTF\">{created}</dcterms:created></cp:coreProperties>");
            Part(zip, "docProps/app.xml",
                "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>AI Insights</Application></Properties>");
            Part(zip, "xl/workbook.xml",
                $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><bookViews><workbookView activeTab=\"0\"/></bookViews><sheets>" +
                string.Concat(sheets.Select((s, i) => $"<sheet name=\"{X(s.Name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            Part(zip, "xl/_rels/workbook.xml.rels",
                $"<Relationships xmlns=\"{PkgRel}\">" +
                string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"{Rel}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) +
                $"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"{Rel}/styles\" Target=\"styles.xml\"/></Relationships>");
            Part(zip, "xl/styles.xml", Styles);
            for (var i = 0; i < sheets.Count; i++) Part(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(sheets[i], i == 0));
        }
        return ms.ToArray();
    }

    static void Part(ZipArchive zip, string name, string xml)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n");
        w.Write(xml);
    }

    static string ContentTypes(int sheets) =>
        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
        string.Concat(Enumerable.Range(1, sheets).Select(i => $"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) +
        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
        "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
        "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>" +
        "</Types>";

    /* The weekly email's palette (Send-CopilotWeeklyReport.ps1, $script:Palette). */
    const string Navy = "FF1F3B5A", HeadDark = "FF1F5C7A", SubHead = "FFBDD7EE", LabelFill = "FF24607F", RowA = "FFDDEBF7", RowB = "FFCFE2F3", Muted = "FF5F6B76", Ink = "FF1B1B1B";

    /// <summary>
    /// The styles, in <see cref="XlsxStyle"/>'s order: fonts (0 plain, 1 bold, 2 the title, 3 muted, 4 white bold, 5 bold
    /// 12, 6 white 12, 7 white bold 12), fills (2 the dark header, 3 the light header, 4 the label, 5 and 6 the rows),
    /// borders (1 thin white), and the formats #,##0 (built in, 3) and m/d/yyyy (164).
    /// </summary>
    static readonly string Styles =
        $"<styleSheet xmlns=\"{Main}\">" +
        "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"m/d/yyyy\"/></numFmts>" +
        "<fonts count=\"8\">" +
        Font(10, false, null) + Font(10, true, null) + Font(15, true, Navy) + Font(10, false, Muted) +
        Font(10, true, "FFFFFFFF") + Font(12, true, Ink) + Font(12, false, "FFFFFFFF") + Font(12, true, "FFFFFFFF") + "</fonts>" +
        "<fills count=\"7\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
        Fill(HeadDark) + Fill(SubHead) + Fill(LabelFill) + Fill(RowA) + Fill(RowB) + "</fills>" +
        "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border>" +
        "<border><left style=\"thin\"><color rgb=\"FFFFFFFF\"/></left><right style=\"thin\"><color rgb=\"FFFFFFFF\"/></right>" +
        "<top style=\"thin\"><color rgb=\"FFFFFFFF\"/></top><bottom style=\"thin\"><color rgb=\"FFFFFFFF\"/></bottom><diagonal/></border></borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
        "<cellXfs count=\"15\">" +
        Xf(0, 0, 0, 0) +                                                  // Plain
        Xf(0, 1, 0, 0) +                                                  // Bold
        Xf(0, 2, 0, 0) +                                                  // Title
        Xf(0, 3, 0, 0) +                                                  // Muted
        Xf(3, 0, 0, 0) +                                                  // Count
        Xf(164, 0, 0, 0) +                                                // Date
        Xf(0, 0, 0, 0, "<alignment vertical=\"top\" wrapText=\"1\"/>") +   // Wrap
        Xf(0, 1, 0, 0, "<alignment vertical=\"top\" wrapText=\"1\"/>") +   // BoldWrap
        Xf(0, 7, 2, 1, "<alignment horizontal=\"center\" vertical=\"center\"/>") +   // HeadDark
        Xf(0, 5, 3, 1, "<alignment horizontal=\"center\" vertical=\"center\"/>") +   // SubHead
        Xf(0, 6, 4, 1, "<alignment vertical=\"center\" indent=\"1\"/>") +            // Label
        Xf(3, 5, 5, 1, "<alignment horizontal=\"center\" vertical=\"center\"/>") +   // RowA
        Xf(3, 5, 6, 1, "<alignment horizontal=\"center\" vertical=\"center\"/>") +   // RowB
        Xf(0, 1, 3, 0, "<alignment vertical=\"center\" wrapText=\"1\"/>") +          // Header
        Xf(0, 3, 0, 0, "<alignment vertical=\"top\" wrapText=\"1\"/>") +             // MutedWrap
        "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

    static string Font(int size, bool bold, string? rgb) =>
        $"<font>{(bold ? "<b/>" : "")}<sz val=\"{size}\"/>{(rgb is null ? "" : $"<color rgb=\"{rgb}\"/>")}<name val=\"Segoe UI\"/><family val=\"2\"/></font>";

    static string Fill(string rgb) => $"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"{rgb}\"/><bgColor indexed=\"64\"/></patternFill></fill>";

    static string Xf(int numFmt, int font, int fill, int border, string? alignment = null) =>
        $"<xf numFmtId=\"{numFmt}\" fontId=\"{font}\" fillId=\"{fill}\" borderId=\"{border}\" xfId=\"0\"" +
        (numFmt > 0 ? " applyNumberFormat=\"1\"" : "") + (font > 0 ? " applyFont=\"1\"" : "") + (fill > 0 ? " applyFill=\"1\"" : "") +
        (border > 0 ? " applyBorder=\"1\"" : "") + (alignment is null ? "/>" : $" applyAlignment=\"1\">{alignment}</xf>");

    static string Sheet(XlsxSheet s, bool selected)
    {
        var sb = new StringBuilder($"<worksheet xmlns=\"{Main}\" xmlns:r=\"{Rel}\"><sheetViews><sheetView workbookViewId=\"0\"");
        if (!s.GridLines) sb.Append(" showGridLines=\"0\"");
        if (selected) sb.Append(" tabSelected=\"1\"");
        if (s.Freeze is { } f && (f.Row > 1 || f.Col > 1))
        {
            var pane = f.Row > 1 && f.Col > 1 ? "bottomRight" : f.Row > 1 ? "bottomLeft" : "topRight";
            sb.Append('>').Append("<pane")
              .Append(f.Col > 1 ? $" xSplit=\"{f.Col - 1}\"" : "").Append(f.Row > 1 ? $" ySplit=\"{f.Row - 1}\"" : "")
              .Append($" topLeftCell=\"{Ref(f.Row, f.Col)}\" activePane=\"{pane}\" state=\"frozen\"/><selection pane=\"{pane}\"/></sheetView>");
        }
        else sb.Append("/>");
        sb.Append("</sheetViews><sheetFormatPr defaultRowHeight=\"15\"/>");
        if (s.Widths.Count > 0)
            sb.Append("<cols>").Append(string.Concat(s.Widths.OrderBy(w => w.Key).Select(w =>
                $"<col min=\"{w.Key}\" max=\"{w.Key}\" width=\"{w.Value.ToString("0.##", CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>"))).Append("</cols>");
        sb.Append("<sheetData>");
        var rows = s.Rows.Select(r => r.Key).Union(s.Heights.Keys).Distinct().Order();
        foreach (var r in rows)
        {
            sb.Append($"<row r=\"{r}\"");
            if (s.Heights.TryGetValue(r, out var h)) sb.Append($" ht=\"{h.ToString("0.##", CultureInfo.InvariantCulture)}\" customHeight=\"1\"");
            var cells = s.Rows.FirstOrDefault(x => x.Key == r).Value;
            if (cells is null || cells.Count == 0) { sb.Append("/>"); continue; }
            sb.Append('>');
            foreach (var (c, (value, style)) in cells) sb.Append(Cell(Ref(r, c), value, style));
            sb.Append("</row>");
        }
        sb.Append("</sheetData>");
        if (s.Merges.Count > 0)
            sb.Append($"<mergeCells count=\"{s.Merges.Count}\">").Append(string.Concat(s.Merges.Select(m => $"<mergeCell ref=\"{X(m)}\"/>"))).Append("</mergeCells>");
        sb.Append("<pageMargins left=\"0.5\" right=\"0.5\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/></worksheet>");
        return sb.ToString();
    }

    static string Cell(string at, object? value, XlsxStyle style)
    {
        var s = style == XlsxStyle.Plain ? "" : $" s=\"{(int)style}\"";
        return value switch
        {
            null => $"<c r=\"{at}\"{s}/>",
            DateTime d => $"<c r=\"{at}\" s=\"{(style == XlsxStyle.Plain ? (int)XlsxStyle.Date : (int)style)}\"><v>{d.ToOADate().ToString("R", CultureInfo.InvariantCulture)}</v></c>",
            sbyte or byte or short or ushort or int or uint or long or ulong or decimal =>
                $"<c r=\"{at}\"{s}><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>",
            double x when double.IsFinite(x) => $"<c r=\"{at}\"{s}><v>{x.ToString("R", CultureInfo.InvariantCulture)}</v></c>",
            float x when float.IsFinite(x) => $"<c r=\"{at}\"{s}><v>{((double)x).ToString("R", CultureInfo.InvariantCulture)}</v></c>",
            _ => $"<c r=\"{at}\" t=\"inlineStr\"{s}><is><t xml:space=\"preserve\">{X(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")}</t></is></c>",
        };
    }

    /// <summary>A cell's address: (1, 1) is A1, (5, 28) is AB5.</summary>
    public static string Ref(int row, int col)
    {
        var letters = "";
        for (var c = col; c > 0; c = (c - 1) / 26) letters = (char)('A' + (c - 1) % 26) + letters;
        return letters + row.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Text made safe for XML: escaped, without the control characters XML 1.0 forbids, at most a cell's 32,767 characters.</summary>
    static string X(string s)
    {
        var sb = new StringBuilder(Math.Min(s.Length, 32767));
        foreach (var ch in s.Length > 32767 ? s[..32767] : s)
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\t' or '\n' or '\r': sb.Append(ch); break;
                case < ' ' or '\uFFFE' or '\uFFFF': break;
                default: sb.Append(ch); break;
            }
        return sb.ToString();
    }
}
