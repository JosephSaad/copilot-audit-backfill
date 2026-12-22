using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CopilotInsights.Data;
using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Caching.Memory;

namespace CopilotInsights.Pages;

/// <summary>
/// The glossary's terms for the page that shows them: site.js reads them to build "Terms on this page" from the terms
/// of the page's information icons, and to find a term a reader types. With format=csv, the terms named (keys=) or of
/// a section (section=) as a list to download, for whoever is given the figures. It reads no usage data and names
/// no one, so anyone signed in may read it.
/// <para>
/// It also takes what readers tell the owner about a term, a metric or a data source (<see cref="GlossaryFeedback"/>): a vote on whether its
/// meaning was clear, and a question or suggestion. Anyone signed in may send them, people the dashboard does not
/// admit to its reports too, since anyone may read the glossary. Each is saved with a line in the audit log, in one
/// transaction. With mine=1, the person's own votes, so the panel shows which they picked; the terms themselves stay
/// one answer, the same for everyone, kept by the browser.
/// </para>
/// </summary>
public sealed class GlossaryTermsModel(Db db, ViewerService viewers, AuditLog audit, IMemoryCache memory, TenantAccessor tenants, ILogger<GlossaryTermsModel> log) : PageModel
{
    /// <summary>Where this answers, as the audit log names it.</summary>
    public const string Address = "/glossary-terms";

    /// <summary>What the Glossary page reads after a form posted back to it: the entry ("Term:key"), then what the person is told.</summary>
    public const string SaidKey = "glossary-said";

    /// <summary>The entry whose form the Glossary page opens after a vote, the kind it starts at, and words to keep.</summary>
    public const string AskKey = "glossary-ask";

    static (Glossary.Catalog Of, string Json, string Tag)? _body;

    /// <summary>The terms as JSON, made again only when the glossary changes (a new release).</summary>
    static (string Json, string Tag) Body()
    {
        var g = Glossary.Current;
        if (_body is { } b && ReferenceEquals(b.Of, g)) return (b.Json, b.Tag);
        var json = JsonSerializer.Serialize(new
        {
            sections = g.Sections.Select(s => new { key = s.Key, name = s.Name }),
            terms = g.Terms.Select(t => new
            {
                key = t.Key,
                @ref = t.Ref,
                since = t.Since,
                changes = Changes(t.Changes),
                name = t.Name,
                section = t.Section,
                @short = t.Short,
                more = t.More,
                examples = t.Examples,
                alsoCalled = t.AlsoCalled,
                notSameAs = t.NotSameAs.Select(k => g.Get(k)).Where(n => n is not null).Select(n => new { key = n!.Key, name = n.Name }),
                proposed = t.Proposed,
            }),
            metrics = g.Metrics.Select(m => new
            {
                key = m.Key,
                @ref = m.Ref,
                since = m.Since,
                changes = Changes(m.Changes),
                target = m.Target is { } x ? x.Text + " " + char.ToUpperInvariant(x.Where[0]) + x.Where[1..] + "; the Glossary page shows its value." : null,
                name = m.Name,
                section = m.Section,
                @short = m.Short,
                calculation = m.Calculation,
                counted = m.Counted,
                days = m.Days,
                setting = m.Setting,
                examples = m.Examples,
                terms = m.Terms.Select(k => g.Get(k)).Where(n => n is not null).Select(n => new { key = n!.Key, name = n.Name }),
                sources = m.Sources.Select(k => g.Source(k)).Where(n => n is not null).Select(n => new { key = n!.Key, name = n.Name }),
                proposed = m.Proposed,
            }),
            sources = g.Sources.Select(d => new
            {
                key = d.Key,
                @ref = d.Ref,
                since = d.Since,
                changes = Changes(d.Changes),
                name = d.Name,
                @short = d.Short,
                captured = d.Captured,
                from = d.From,
                refresh = d.Refresh,
                history = d.History,
                detail = d.Detail,
                kept = d.Kept,
                limits = d.Limits,
            }),
        });
        var tag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..16] + "\"";
        _body = (g, json, tag);
        return (json, tag);
    }

    /// <summary>
    /// An entry's changes as the panel shows them: the release, what changed, what it said before and why, newest
    /// first. Who approved each is left to the Glossary page, which hides it in privacy mode: this answer is the same for everyone.
    /// </summary>
    static IEnumerable<object> Changes(IReadOnlyList<EntryChange> changes) => changes.OrderByDescending(c => Glossary.ReleaseOrder(c.Release))
        .Select(c => new { release = c.Release, what = Glossary.FieldMeaning(c.Field), was = c.Was, why = c.Why });

    public async Task<IActionResult> OnGetAsync(string? format, string? keys, string? section, string? metrics, string? part, string? mine)
    {
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
            return part == "metrics" ? MetricsCsv(metrics, section) : part == "sources" ? SourcesCsv() : Csv(keys, section, metrics);
        if (mine == "1") return await MineAsync();
        var (json, tag) = Body();
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = tag;
        if (Request.Headers.IfNoneMatch.ToString() == tag) return StatusCode(304);
        return Content(json, "application/json", Encoding.UTF8);
    }

    /// <summary>
    /// The person's own votes, by subject and key ("Term:licensed"), and the directory's owners as set (the panel picks
    /// an entry's own, then its section's, then the whole directory's): never kept by the browser, since either changes.
    /// </summary>
    async Task<IActionResult> MineAsync()
    {
        Response.Headers.CacheControl = "no-store";
        var viewer = await viewers.GetAsync();
        IReadOnlyDictionary<string, string> ratings;
        try { ratings = await GlossaryFeedback.VotesOfAsync(db, Who(viewer)); }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            /* Before the table is installed, or a database that cannot be read: no votes shown, the entries still are. */
            log.LogWarning(ex, "The glossary votes could not be read.");
            ratings = new Dictionary<string, string>();
        }
        DirectoryOwners owners;
        try { owners = await DirectoryOwners.ReadAsync(db); }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            log.LogWarning(ex, "The directory's owners could not be read.");
            owners = DirectoryOwners.Empty;
        }
        return new JsonResult(new
        {
            ratings,
            owners = owners.All.Select(o => new { scope = o.Scope, key = o.KeyName, owner = o.Owner, contact = o.Contact }),
        });
    }

    /// <summary>
    /// A question or suggestion about a term, a metric or a data source. From the panel (fetch, JSON back) or the
    /// Glossary page's form (back to the page, the answer under the entry). Refused, the person is told why, in the same
    /// words both ways.
    /// </summary>
    public async Task<IActionResult> OnPostAskAsync(string? subject, string? key, string? kind, string? text, string? page)
    {
        var viewer = await viewers.GetAsync();
        var refused = GlossaryFeedback.Check(Glossary.Current, subject, key, kind, text, out var clean);
        if (refused is not null) return Answer(false, refused, GlossaryFeedback.Find(subject, key), page, kept: text);
        var e = clean.Entry;
        var upn = Who(viewer);
        var from = GlossaryFeedback.CleanPath(page);
        try
        {
            if (await GlossaryFeedback.SentLastDayAsync(db, upn) >= GlossaryFeedback.PerDay)
            {
                await audit.WriteAsync(viewer, "Denied", Address, null, $"glossary question on {e.Subject} {e.Key} refused: {GlossaryFeedback.PerDay} sent in the last day");
                return Answer(false, GlossaryFeedback.TooMany, e, page, status: 429);
            }
            int? id;
            using (var scope = Scope())
            {
                id = await GlossaryFeedback.AddAsync(db, e, clean.Kind, clean.Text, from, upn);
                await audit.WriteAsync(viewer, id is null ? "Denied" : "Change", Address, null, id is null
                    ? $"glossary question on {e.Subject} {e.Key} refused: {GlossaryFeedback.PerDay} sent in the last day"
                    : $"glossary feedback {id} on {e.Subject} {e.Key}: {GlossaryFeedback.KindLabel(clean.Kind)}" + (from is null ? "" : $", from {from}"));
                scope.Complete();
            }
            return id is null ? Answer(false, GlossaryFeedback.TooMany, e, page, status: 429) : Answer(true, GlossaryFeedback.Sent, e, page);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or AuditLogUnavailableException))
        {
            return Answer(false, Incident.Note(log, ex, "It was not sent"), e, page, status: 500, kept: text);
        }
    }

    /// <summary>
    /// A vote on whether an entry's meaning was clear: Useful, Not useful or Vague, one a person an entry. The same vote
    /// again takes it back. After Not useful or Vague, the question form is offered, started at the kind that fits.
    /// </summary>
    public async Task<IActionResult> OnPostRateAsync(string? subject, string? key, string? rating, string? page)
    {
        var viewer = await viewers.GetAsync();
        if (GlossaryFeedback.Find(subject, key) is not { } e) return Answer(false, "That is not in the glossary.", null, page);
        if (GlossaryFeedback.Rating(rating) is not { } r) return Answer(false, "Choose Useful, Not useful or Vague.", e, page);
        var upn = Who(viewer);
        if (!CountVote(upn))
        {
            await audit.WriteAsync(viewer, "Denied", Address, null, $"glossary vote on {e.Subject} {e.Key} refused: {GlossaryFeedback.VotesPerDay} in the last day");
            return Answer(false, GlossaryFeedback.TooManyVotes, e, page, status: 429);
        }
        try
        {
            string? now;
            using (var scope = Scope())
            {
                now = await GlossaryFeedback.RateAsync(db, e, r, upn);
                await audit.WriteAsync(viewer, "Change", Address, null, $"glossary vote on {e.Subject} {e.Key}: {(now is null ? "taken back" : GlossaryFeedback.RatingLabel(now))}");
                scope.Complete();
            }
            var ask = GlossaryFeedback.KindAfter(now);
            var said = now is null ? GlossaryFeedback.TakenBack : ask is null ? GlossaryFeedback.Thanks : GlossaryFeedback.ThanksTellUs;
            if (Json) return new JsonResult(new { ok = true, message = said, rating = now, ask });
            if (ask is not null) TempData[AskKey] = GlossaryFeedback.VoteKey(e.Subject, e.Key) + "\n" + ask;
            return Answer(true, said, e, page);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or AuditLogUnavailableException))
        {
            return Answer(false, Incident.Note(log, ex, "Your vote was not saved"), e, page, status: 500);
        }
    }

    /// <summary>Who sent it, as it is kept: the person's sign-in (UPN), or the account they signed in with where it has none.</summary>
    static string Who(Viewer viewer) => AuditLog.Fit(viewer.Upn ?? viewer.WindowsName, 256)!;

    /// <summary>Whether the request came from the panel's script, which reads the answer as JSON.</summary>
    bool Json => Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The answer: JSON to the panel; to the Glossary page's form, back to the page it was sent from, at the entry, with
    /// what the person is told kept for the page to show under it (and, refused, the words they wrote, to send again).
    /// </summary>
    IActionResult Answer(bool ok, string message, GlossaryEntry? entry, string? page, int status = 400, string? kept = null)
    {
        if (Json) return new JsonResult(new { ok, message }) { StatusCode = ok ? 200 : status };
        var id = entry is null ? "" : GlossaryFeedback.VoteKey(entry.Subject, entry.Key);
        TempData[SaidKey] = id + "\n" + message;
        if (!ok && entry is not null && kept is { Length: > 0 and <= GlossaryFeedback.TextMax })
            TempData[AskKey] = id + "\n" + (Request.Form["kind"].ToString() is { Length: > 0 } k ? k : "Question") + "\n" + kept;
        var back = GlossaryFeedback.CleanPath(page) is { } p && p.StartsWith(GlossaryModel.Address, StringComparison.OrdinalIgnoreCase) ? p : GlossaryModel.Address;
        var at = entry?.Href.IndexOf('#') is int i and >= 0 ? entry.Href[i..] : "";
        /* Back on the tab the entry is shown on: a metric's or a data source's form was sent from that tab. */
        var tab = entry?.Subject switch { "Metric" => "?tab=metrics", "Source" => "?tab=sources", _ => "" };
        return LocalRedirect(back + tab + at);
    }

    /// <summary>The save and its audit row commit together, or neither does, as an administrator's change does.</summary>
    static System.Transactions.TransactionScope Scope() => new(System.Transactions.TransactionScopeOption.Required,
        new System.Transactions.TransactionOptions { IsolationLevel = System.Transactions.IsolationLevel.ReadCommitted, Timeout = TimeSpan.FromMinutes(1) },
        System.Transactions.TransactionScopeAsyncFlowOption.Enabled);

    /// <summary>Counts a vote against the person's day on this web server; false once they reached the day's most.</summary>
    bool CountVote(string upn)
    {
        var day = memory.GetOrCreate("glossary-votes|" + tenants.Current.Name + "|" + upn.ToLowerInvariant(), e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1);
            e.Size = 1;
            return new int[1];
        })!;
        return Interlocked.Increment(ref day[0]) <= GlossaryFeedback.VotesPerDay;
    }

    static HashSet<string> Keys(string? keys) =>
        (keys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(400).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The metrics named, or a section's, with how each is calculated and the data it comes from.</summary>
    IActionResult MetricsCsv(string? keys, string? section)
    {
        var g = Glossary.Current;
        var wanted = Keys(keys);
        var sb = new StringBuilder("Ref,Metric,What it shows,How it's calculated,Who is counted,Days,Data from,Terms,Status\r\n");
        foreach (var m in g.Metrics.Where(m => wanted.Contains(m.Key) || (section is not null && string.Equals(m.Section, section, StringComparison.OrdinalIgnoreCase))))
            sb.Append(string.Join(",", new[] { m.Ref, m.Name, m.Short, m.Calculation, m.Counted, m.Days,
                string.Join("; ", m.Sources.Select(k => g.Source(k)?.Name ?? k)), string.Join("; ", m.Terms.Select(k => g.Get(k)?.Name ?? k)), m.Proposed ? "Proposed" : "Agreed" }.Select(Cell))).Append("\r\n");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", "Glossary - metrics.csv");
    }

    /// <summary>Every data source: how it is captured, where from, how fresh, how far back.</summary>
    IActionResult SourcesCsv()
    {
        var sb = new StringBuilder("Ref,Data source,What it holds,How it is captured,Comes from,How fresh,Goes back,One record is,Kept,What it cannot tell\r\n");
        foreach (var d in Glossary.Current.Sources)
            sb.Append(string.Join(",", new[] { d.Ref, d.Name, d.Short, d.Captured, d.From, d.Refresh, d.History, d.Detail, d.Kept, d.Limits }.Select(Cell))).Append("\r\n");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", "Glossary - data sources.csv");
    }

    IActionResult Csv(string? keys, string? section, string? metrics)
    {
        var g = Glossary.Current;
        var wanted = Keys(keys);
        /* A page's download: its terms, then its metrics with their calculations, in one file. */
        var wantedMetrics = Keys(metrics);
        var terms = g.Terms.Where(t => wanted.Contains(t.Key) || (section is not null && string.Equals(t.Section, section, StringComparison.OrdinalIgnoreCase))).ToList();
        var sb = new StringBuilder();
        sb.Append("Ref,Term,Meaning,More,Example,Section,Status\r\n");
        foreach (var t in terms)
            sb.Append(string.Join(",", new[] { t.Ref, t.Name, t.Short, t.More, t.Examples.FirstOrDefault() ?? "", g.Sections.FirstOrDefault(s => s.Key == t.Section)?.Name ?? t.Section, t.Proposed ? "Proposed" : "Agreed" }.Select(Cell))).Append("\r\n");
        if (wantedMetrics.Count > 0)
        {
            sb.Append("\r\nRef,Metric,What it shows,How it's calculated,Who is counted,Days,Data from\r\n");
            foreach (var m in g.Metrics.Where(m => wantedMetrics.Contains(m.Key)))
                sb.Append(string.Join(",", new[] { m.Ref, m.Name, m.Short, m.Calculation, m.Counted, m.Days, string.Join("; ", m.Sources.Select(k => g.Source(k)?.Name ?? k)) }.Select(Cell))).Append("\r\n");
        }
        var name = section is not null && g.Sections.FirstOrDefault(s => string.Equals(s.Key, section, StringComparison.OrdinalIgnoreCase)) is { } sec
            ? "Glossary - " + sec.Name : "Glossary - terms";
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", Safe(name) + ".csv");
    }

    /// <summary>A cell as a spreadsheet reads it, and never as a formula.</summary>
    static string Cell(string s)
    {
        s = s.Replace("\r", "").Replace("\n", " ");
        if (s.Length > 0 && "=+-@\t".Contains(s[0])) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch));
}
