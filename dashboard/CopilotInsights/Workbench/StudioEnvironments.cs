using System.Globalization;
using System.Text;

namespace Governance.Web.Infrastructure;

/// <summary>
/// The Copilot Studio personal environments list (dash.StudioEnvironment): who has a developer environment, from the
/// list the platform team keeps. Read each night by tools\Import-StudioEnvironments.ps1, or uploaded here as the list's
/// CSV export (Seat groups). Each load replaces the list whole and is recorded in dash.StudioEnvironmentLoad.
/// </summary>
public static class StudioEnvironments
{
    public sealed record Row(string Upn, string? EnvironmentId, string? Status, bool? Attested, DateTime? RequestedUtc);
    public sealed record Parsed(IReadOnlyList<Row> Rows, int Skipped, string? Problem);

    public sealed class LoadRow
    {
        public DateTime LoadedUtc { get; set; }
        public string Source { get; set; } = "";
        public string? LoadedBy { get; set; }
        public string? FileName { get; set; }
        public int RowsRead { get; set; }
        public int WithEnvironment { get; set; }
        public int RowsSkipped { get; set; }
    }

    /// <summary>
    /// The list's CSV export: the sign-in from its Title column (or any column of name@domain values), and the
    /// environment's ID, the request's status, the attestation and the request date where the headings name them. One
    /// row per person: one with an environment ID wins over one without, then the later request. Pure, for the tests.
    /// </summary>
    public static Parsed Parse(string csv)
    {
        var lines = ParseCsv(csv ?? "");
        if (lines.Count < 2) return new([], 0, "The file has no rows under its headings.");
        var head = lines[0].Select(h => h.Trim().Trim('﻿')).ToList();
        int Col(params string[] names) => head.FindIndex(h => names.Any(n => string.Equals(h, n, StringComparison.OrdinalIgnoreCase)));
        bool Upns(int c) => lines.Skip(1).Take(50).Any(l => c < l.Count && l[c].Contains('@'));
        var upnCol = Col("Title", "UserPrincipalName", "User principal name", "Sign-in name", "Email", "Upn");
        if (upnCol < 0 || !Upns(upnCol)) upnCol = Enumerable.Range(0, head.Count).Where(Upns).DefaultIfEmpty(-1).First();
        if (upnCol < 0) return new([], lines.Count - 1, "No column of sign-in names (name@domain) was found. Export the list as CSV with its Title column.");
        var envCol = Col("Environment ID", "EnvironmentId", "Environment Id");
        var statusCol = Col("Request Status", "RequestStatus", "Status");
        var attestCol = Col("Attestation", "Attested");
        var createdCol = Col("Created", "Requested");
        string? At(List<string> l, int c) => c >= 0 && c < l.Count && !string.IsNullOrWhiteSpace(l[c]) ? l[c].Trim() : null;

        var rows = new List<Row>(); var skipped = 0;
        foreach (var l in lines.Skip(1))
        {
            var upn = At(l, upnCol);
            if (upn is null || !upn.Contains('@') || upn.Contains(' ') || upn.Length > 256) { skipped++; continue; }
            DateTime? created = DateTime.TryParse(At(l, createdCol), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
            bool? attested = At(l, attestCol)?.ToLowerInvariant() switch { "yes" or "true" or "1" => true, "no" or "false" or "0" => false, _ => null };
            rows.Add(new Row(upn.ToLowerInvariant(), Cut(At(l, envCol), 100), Cut(At(l, statusCol), 100), attested, created));
        }
        var one = rows.GroupBy(r => r.Upn, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(r => r.EnvironmentId is not null).ThenByDescending(r => r.RequestedUtc ?? DateTime.MinValue).First())
            .ToList();
        return new(one, skipped, null);
    }

    static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>RFC 4180: quoted fields, doubled quotes, commas and line breaks inside quotes.</summary>
    static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var field = new StringBuilder(); var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else field.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '"': quoted = true; break;
                case ',': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n': row.Add(field.ToString()); field.Clear(); if (row.Any(f => f.Length > 0)) rows.Add(row); row = new List<string>(); break;
                default: field.Append(ch); break;
            }
        }
        row.Add(field.ToString());
        if (row.Any(f => f.Length > 0)) rows.Add(row);
        return rows;
    }

    /// <summary>Replaces the list whole and records the load, in one transaction.</summary>
    public static async Task SaveAsync(CopilotInsights.Infrastructure.Db insights, Parsed parsed, string source, string? by, string? fileName)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(parsed.Rows.Select(r => new
        {
            u = r.Upn, e = r.EnvironmentId, s = r.Status, a = r.Attested, d = r.RequestedUtc?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        }));
        await insights.ExecuteAsync(
            """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DELETE FROM dash.StudioEnvironment;
            INSERT INTO dash.StudioEnvironment (UserPrincipalName, EnvironmentId, RequestStatus, Attested, RequestedUtc)
            SELECT j.u, j.e, j.s, j.a, TRY_CONVERT(datetime2(0), j.d)
            FROM OPENJSON(@rows) WITH (u nvarchar(256) '$.u', e nvarchar(100) '$.e', s nvarchar(100) '$.s', a bit '$.a', d nvarchar(30) '$.d') AS j;
            INSERT INTO dash.StudioEnvironmentLoad (Source, LoadedBy, FileName, RowsRead, WithEnvironment, RowsSkipped)
            VALUES (@source, @by, @fileName, @read, @with, @skipped);
            COMMIT TRANSACTION;
            """,
            new
            {
                rows = json, source, by = Fit(by, 256), fileName = Fit(fileName, 260), read = parsed.Rows.Count,
                with = parsed.Rows.Count(r => r.EnvironmentId is not null), skipped = parsed.Skipped,
            });
    }

    static string? Fit(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>The latest load, or null when the list was never loaded (or its tables are not installed).</summary>
    public static async Task<LoadRow?> LatestAsync(CopilotInsights.Infrastructure.Db insights) =>
        (await insights.QueryAsync<LoadRow>(
            """
            IF OBJECT_ID(N'dash.StudioEnvironmentLoad', N'U') IS NOT NULL
                EXEC (N'SELECT TOP (1) LoadedUtc, Source, LoadedBy, FileName, RowsRead, WithEnvironment, RowsSkipped FROM dash.StudioEnvironmentLoad ORDER BY LoadId DESC;');
            """)).FirstOrDefault();
}
