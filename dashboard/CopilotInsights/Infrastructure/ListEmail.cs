using System.Text;

namespace CopilotInsights.Infrastructure;

/// <summary>A list as its CSV export holds it: the headings, then each row's values as text.</summary>
public static class CsvText
{
    /// <summary>
    /// Reads a CSV file as the dashboard writes them: UTF-8 with or without its mark, a comma between values, a value
    /// with a comma, a quote or a line break in quotes, a quote inside doubled. A short row is filled out with blanks.
    /// </summary>
    public static (IReadOnlyList<string> Headers, List<string[]> Rows) Parse(byte[] csv)
    {
        var text = Encoding.UTF8.GetString(csv);
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var all = new List<List<string>>();
        var row = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        var any = false;
        void EndValue() { row.Add(value.ToString()); value.Clear(); }
        void EndRow() { EndValue(); all.Add(row); row = []; any = false; }
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch != '"') value.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { value.Append('"'); i++; }
                else quoted = false;
                continue;
            }
            switch (ch)
            {
                case '"': quoted = true; any = true; break;
                case ',': EndValue(); any = true; break;
                case '\r': break;
                case '\n': if (any || value.Length > 0 || row.Count > 0) EndRow(); break;
                default: value.Append(ch); any = true; break;
            }
        }
        if (any || value.Length > 0 || row.Count > 0) EndRow();
        if (all.Count == 0) return ([], []);
        var headers = all[0];
        return (headers, all.Skip(1).Select(r => Enumerable.Range(0, headers.Count).Select(i => i < r.Count ? r[i] : "").ToArray()).ToList());
    }
}

public static partial class ReportEmail
{
    /// <summary>The most rows of a list an email shows in its body: a page of the report. The whole list goes with it as a file.</summary>
    public const int ListRows = 50;

    /// <summary>The most columns of a list an email shows in its body, so it reads on a phone; the file has them all.</summary>
    public const int ListColumns = 7;

    /// <summary>
    /// The largest file an email carries: what a mail server that takes 10 MB a message still takes once the file is
    /// encoded for sending. A larger one is not sent, and the email says to export the list from the report.
    /// </summary>
    public const int ListFileBytes = 7 * 1024 * 1024;

    /// <summary>A list file larger than this is sent zipped: a CSV shrinks to about a tenth.</summary>
    public const int ZipOver = 1024 * 1024;

    /// <summary>
    /// The file a list's email carries: the CSV as it is, or, when it is large, a zip holding it under the same name.
    /// Null when even that is more than an email carries.
    /// </summary>
    public static (string Name, byte[] Data)? ListFile(string name, byte[] csv)
    {
        if (csv.Length <= ZipOver) return (name, csv);
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal).Open())
            entry.Write(csv);
        return ms.Length > ListFileBytes ? null : (System.IO.Path.ChangeExtension(name, ".zip"), ms.ToArray());
    }

    public sealed record ListMessage(string Subject, string Html, string Text, int Figures, int RowsShown);

    /// <summary>
    /// The email of a report that is a list: its headline figures, the first rows of the list as the report orders them,
    /// and a line saying where the rest is (the file sent with it). For the reports whose point is the list: the
    /// Copilot Seat Management reports and a manager's own people. Inline styles only: mail apps drop style sheets.
    /// </summary>
    /// <param name="rows">The rows to show, already cut to <see cref="ListRows"/> and <see cref="ListColumns"/>.</param>
    /// <param name="total">How many rows the whole list has.</param>
    /// <param name="fileName">The file sent with the email holding the whole list, or null when none goes.</param>
    /// <param name="subject">The subject, where the count of records says nothing (a list of figures); else the title and the count.</param>
    public static ListMessage ComposeList(string section, string title, string sub, IReadOnlyList<string> notes,
        IReadOnlyList<(string Label, string Value)> figures, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows, int total,
        string? fileName, string? subject, string? reportUrl, string? manageUrl, string when)
    {
        subject ??= $"{title}: {total:#,0} {(total == 1 ? "record" : "records")}";
        var h = new StringBuilder();
        var t = new StringBuilder();
        h.Append($"<!DOCTYPE html><html><head><meta charset=\"utf-8\"/><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/></head><body style=\"margin:0;padding:0;background:#f4f6f5\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#f4f6f5\"><tr><td align=\"center\" style=\"padding:18px 8px\">");
        h.Append($"<table role=\"presentation\" width=\"{Width}\" cellpadding=\"0\" cellspacing=\"0\" style=\"width:100%;max-width:{Width}px;background:#ffffff;border:1px solid {Rule};border-radius:8px;font-family:Segoe UI,Arial,sans-serif;color:{Ink}\"><tr><td style=\"padding:20px 22px\">");
        h.Append($"<div style=\"font-size:12px;color:{Faint};text-transform:uppercase;letter-spacing:.04em\">AI Insights · {E(section)}</div>");
        h.Append($"<h1 style=\"font-size:21px;margin:4px 0 2px;color:{Ink}\">{E(title)}</h1>");
        h.Append($"<div style=\"font-size:13px;color:{Muted}\">{E(sub)}</div>");
        t.AppendLine(title).AppendLine(sub).AppendLine();
        foreach (var note in notes)
        {
            h.Append($"<p style=\"font-size:13px;background:#fbf0de;color:{Ink};padding:8px 10px;border-radius:6px;margin:12px 0 0\">{E(note)}</p>");
            t.AppendLine(note).AppendLine();
        }

        /* The headline figures, three to a row. */
        if (figures.Count > 0)
        {
            h.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin-top:14px;border-collapse:separate;border-spacing:0 8px\">");
            foreach (var chunk in figures.Chunk(3))
            {
                h.Append("<tr>");
                for (var i = 0; i < 3; i++)
                {
                    var pad = i < 2 ? "padding-right:8px;" : "";
                    if (i >= chunk.Length) { h.Append($"<td width=\"33%\" style=\"{pad}\"></td>"); continue; }
                    h.Append($"<td width=\"33%\" valign=\"top\" style=\"{pad}\"><div style=\"border:1px solid {Rule};border-radius:8px;padding:10px 12px\">" +
                             $"<div style=\"font-size:12px;color:{Muted}\">{E(chunk[i].Label)}</div><div style=\"font-size:22px;font-weight:600;color:{Ink};margin-top:2px\">{E(chunk[i].Value)}</div></div></td>");
                    t.AppendLine($"{chunk[i].Label}: {chunk[i].Value}");
                }
                h.Append("</tr>");
            }
            h.Append("</table>");
            t.AppendLine();
        }

        /* The list's first rows. */
        if (total == 0)
        {
            h.Append($"<p style=\"font-size:14px;margin-top:14px\">Nobody and nothing is on this list today.</p>");
            t.AppendLine("Nobody and nothing is on this list today.");
        }
        else
        {
            h.Append($"<table cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"border-collapse:collapse;font-size:12px;margin-top:14px\"><thead><tr>");
            foreach (var head in headers)
                h.Append($"<th align=\"left\" style=\"text-align:left;padding:6px 8px 6px 0;border-bottom:2px solid {Rule};color:{Muted};font-weight:600\">{E(head)}</th>");
            h.Append("</tr></thead><tbody>");
            t.AppendLine(string.Join(" | ", headers));
            foreach (var row in rows)
            {
                h.Append("<tr>");
                foreach (var cell in row) h.Append($"<td valign=\"top\" style=\"padding:6px 8px 6px 0;border-bottom:1px solid {Rule};color:{Ink}\">{E(cell)}</td>");
                h.Append("</tr>");
                t.AppendLine(string.Join(" | ", row));
            }
            h.Append("</tbody></table>");
            var rest = rows.Count < total
                ? $"The first {rows.Count:#,0} of {total:#,0} records are shown. " + (fileName is null ? "The whole list is on the report, where it can be exported." : $"All {total:#,0} are in the file sent with this email, {fileName}, with every column.")
                : fileName is null ? null : $"The same list is in the file sent with this email, {fileName}, with every column.";
            if (rest is not null)
            {
                h.Append($"<p style=\"font-size:12px;color:{Muted};margin-top:10px\">{E(rest)}</p>");
                t.AppendLine().AppendLine(rest);
            }
        }

        if (reportUrl is not null)
        {
            h.Append($"<p style=\"margin:20px 0 0\"><a href=\"{E(reportUrl)}\" style=\"display:inline-block;background:{Accent};color:#ffffff;text-decoration:none;padding:9px 16px;border-radius:6px;font-weight:600;font-size:14px\">Open the report</a></p>");
            t.AppendLine().AppendLine($"Open the report: {reportUrl}");
        }
        var foot = $"You subscribed to this list, sent {when}. It is built at each send with your access as it is then, and holds the list as it was at that moment. It names people: handle it as you would the report.";
        h.Append($"<p style=\"font-size:11px;color:{Faint};margin:22px 0 0\">{E(foot)}" +
                 (manageUrl is null ? "" : $" <a href=\"{E(manageUrl)}\" style=\"color:{Accent}\">Change or stop it in My subscriptions</a>.") + "</p>");
        t.AppendLine().AppendLine(foot + (manageUrl is null ? "" : $" Change or stop it: {manageUrl}"));
        h.Append("</td></tr></table></td></tr></table></body></html>");
        return new(subject, h.ToString(), t.ToString(), figures.Count, rows.Count);
    }
}
