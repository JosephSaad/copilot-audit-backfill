using System.Reflection;
using System.Text.RegularExpressions;
using CopilotInsights.Pages;

namespace CopilotInsights.Infrastructure;

/// <summary>Who a Help article is for.</summary>
public enum HelpFor
{
    /// <summary>Everyone who may open Help.</summary>
    Everyone,
    /// <summary>People whose menu has one of the article's sections.</summary>
    Sections,
    /// <summary>People whose menu has Copilot Seat Management (or, with the whole Workbench, one of its sections).</summary>
    Seats,
    /// <summary>People with at least one Admin page.</summary>
    AnyAdmin,
    /// <summary>Full administrators: installing, the pipeline, the schema, the scripts.</summary>
    FullAdmin,
}

/// <summary>
/// What of a person decides the Help articles they may read: the sections and reports in their menu, whether they have
/// seat management, and whether they administer. Taken from the menu they are shown, so Help offers an article about
/// a section or a report only to someone who has it.
/// </summary>
public sealed record HelpReader(IReadOnlySet<string> Sections, IReadOnlySet<string> Reports, bool Seats, bool AnyAdmin, bool FullAdmin)
{
    public static string Report(string section, string title) => section + "\u203a" + title;

    public static HelpReader From(Viewer? viewer, IReadOnlyList<NavGroup> menu)
    {
        var reports = menu.Where(g => SiteMenu.IsReports(SiteMenu.PartOf(g))).ToList();
        return new(reports.Select(g => g.Persona).ToHashSet(StringComparer.OrdinalIgnoreCase),
            reports.SelectMany(g => g.Pages.Select(p => Report(g.Persona, p.Title))).ToHashSet(StringComparer.OrdinalIgnoreCase),
            menu.Any(g => SiteMenu.PartOf(g) == SiteMenu.Part.Workbench), viewer?.AnyAdmin == true, viewer?.IsAdmin == true);
    }
}

/// <summary>One article: a part of a guide under one heading, with who it is for.</summary>
public sealed class HelpArticle(string doc, string slug, string title, string? under, IReadOnlyList<string> lines, HelpFor @for, IReadOnlyList<string> sections)
{
    public string Doc { get; } = doc;
    public string Slug { get; } = slug;
    public string Title { get; } = title;
    /// <summary>The heading this one sits under in its guide, if any.</summary>
    public string? Under { get; } = under;
    public IReadOnlyList<string> Lines { get; } = lines;
    public HelpFor For { get; } = @for;
    /// <summary>For <see cref="HelpFor.Sections"/>: the sections, any one of which opens it.</summary>
    public IReadOnlyList<string> Sections { get; } = sections;
    /// <summary>A list of one section's reports, cut from the guide's table of them: its rows are shown by report.</summary>
    public bool ListsReports { get; init; }
    public string Address => $"{HelpLibrary.Address}/{Doc}/{Slug}";

    /// <summary>The article's lines as a search reads them: without their marks, with the anchor of the paragraph each opens.</summary>
    internal IReadOnlyList<(string Text, string Low, string? Anchor)> Units => _units ??=
        [.. Lines.Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith("```", StringComparison.Ordinal) && !Regex.IsMatch(l, @"^\s*\|?[\s:\-|]+\|?\s*$"))
            .Select(l => (Text: Markdown.Plain(l.Replace('|', ' ')), Anchor: Markdown.LeadOf(l) is { } lead ? Markdown.Slug(lead) : null))
            .Where(u => u.Text.Length > 0).Select(u => (u.Text, u.Text.ToLowerInvariant(), u.Anchor))];
    IReadOnlyList<(string Text, string Low, string? Anchor)>? _units;
}

/// <summary>A guide: one Markdown file, as its articles.</summary>
public sealed record HelpGuide(string Key, string Title, string What, IReadOnlyList<HelpArticle> Articles);

/// <summary>A search's find: the article, the line that matched best, and where in the article it is.</summary>
public sealed record HelpHit(HelpArticle Article, string Snippet, string? Anchor, int Score)
{
    public string Address => Anchor is null ? Article.Address : Article.Address + "#" + Anchor;
}

/// <summary>
/// Help: the guides in docs/ (and the runbook), built into the dashboard as they stand at each build and cut into
/// articles at their headings, so an article is never a second copy to keep in step. Each article is for someone:
/// everyone, the people with a section, the people with seat management, administrators, or full administrators
/// (<see cref="HelpFor"/>). An article not open to a person is not listed, not found by a search, not linked to from
/// another article, and not opened by its address. A guide with no rule here is for full administrators only.
/// </summary>
public sealed partial class HelpLibrary
{
    public const string Address = "/help";

    [GeneratedRegex(@"^(#{1,3})\s+(.*?)\s*#*\s*$")] private static partial Regex Heading();
    [GeneratedRegex(@"[a-z0-9]+")] private static partial Regex Word();
    [GeneratedRegex(@"\s*\(\d+\.\d+(\.\d+)?\)\s*$")] private static partial Regex Release();

    /// <summary>A heading as an article's title: without its marks, and without the release it was written in.</summary>
    static string TitleOf(string heading) => Release().Replace(Markdown.Plain(heading), "");

    /// <summary>The guides in the order Help lists them, each with who it is for unless a heading says otherwise, and what it is.</summary>
    internal static readonly (string Key, HelpFor For, string What)[] Docs =
    [
        ("how-to", HelpFor.Everyone, "Everyday tasks, step by step"),
        ("dashboard", HelpFor.Everyone, "What the reports show and how they count"),
        ("security-coverage", HelpFor.Sections, "Which Purview AI security signals the dashboard covers"),
        ("governance-user-guide", HelpFor.Seats, "Seat management and the Workbench, by role"),
        ("operations", HelpFor.AnyAdmin, "Running the dashboard: every Admin page and task"),
        ("entra-sign-in", HelpFor.FullAdmin, "Signing in through Microsoft Entra ID"),
        ("deployment", HelpFor.FullAdmin, "Installing the pipeline and the dashboard"),
        ("build-from-source", HelpFor.FullAdmin, "Building a release from its source"),
        ("runbook", HelpFor.FullAdmin, "The pipeline, day to day"),
        ("scripts", HelpFor.FullAdmin, "Every script and what it does"),
        ("reporting", HelpFor.FullAdmin, "The reporting model for Power BI"),
        ("reporting-reference", HelpFor.FullAdmin, "Every reporting table and column"),
        ("weekly-report", HelpFor.FullAdmin, "The weekly report"),
        ("reporting-directory-process", HelpFor.FullAdmin, "How definitions, metrics and data sources are kept and changed"),
        ("foundry-usage", HelpFor.FullAdmin, "Reading Foundry and Azure OpenAI use"),
        ("github-copilot-usage", HelpFor.FullAdmin, "Reading GitHub Copilot use"),
        ("gateway-limits-agents", HelpFor.FullAdmin, "The AI gateway, spend limits and agent policies"),
        ("governance-runbook", HelpFor.FullAdmin, "Running the Workbench"),
        ("governance-decisions", HelpFor.FullAdmin, "The Workbench's design decisions"),
        ("governance-test-environment", HelpFor.FullAdmin, "A test environment for the Workbench"),
        ("schema", HelpFor.FullAdmin, "Every table, view and column"),
    ];

    /// <summary>The sections that open a guide that is for the people with a section (<see cref="HelpFor.Sections"/>).</summary>
    internal static readonly Dictionary<string, string[]> DocSections = new(StringComparer.Ordinal) { ["security-coverage"] = ["Security"] };

    /// <summary>
    /// Headings that are for someone other than their guide's readers, by guide and the words the heading begins with.
    /// A heading under one of these (a third-level one) is for the same people unless it has a rule of its own.
    /// </summary>
    internal static readonly (string Doc, string Heading, HelpFor For, string[] Sections)[] Rules =
    [
        ("dashboard", "Governance Workbench pages", HelpFor.Seats, []),
        ("dashboard", "Forecasts and recommendations", HelpFor.Sections, ["Forecasting", "Licensing"]),
        ("dashboard", "Targets, value, training and champions", HelpFor.Sections, ["Leadership", "Adoption", "Enablement"]),
        ("dashboard", "Data sources", HelpFor.AnyAdmin, []),
        ("dashboard", "More than one tenant", HelpFor.AnyAdmin, []),
        ("dashboard", "Email, alerts and digests", HelpFor.AnyAdmin, []),
        ("dashboard", "Assumptions:", HelpFor.AnyAdmin, []),
        ("dashboard", "Value names", HelpFor.AnyAdmin, []),
        ("dashboard", "The data API", HelpFor.FullAdmin, []),
        ("dashboard", "Installing it on IIS", HelpFor.FullAdmin, []),
        ("dashboard", "Enrolling the first administrator", HelpFor.FullAdmin, []),
        ("dashboard", "Running it", HelpFor.FullAdmin, []),
        ("dashboard", "Trying it on a demo database", HelpFor.FullAdmin, []),
        ("dashboard", "Not yet proven", HelpFor.FullAdmin, []),
    ];

    /// <summary>The guide's table of every report by section, which becomes one article a section.</summary>
    const string ReportsTable = "| Persona | Page |";

    public IReadOnlyList<HelpGuide> Guides { get; }
    public IReadOnlyList<HelpArticle> Articles { get; }

    readonly Dictionary<string, (HelpArticle Article, string? Anchor)> _anchors = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, IReadOnlyList<string>> _rows = new(StringComparer.OrdinalIgnoreCase);

    static readonly Lazy<HelpLibrary> Built = new(() => From(Embedded()));

    /// <summary>The guides built into the dashboard.</summary>
    public static HelpLibrary Current => Built.Value;

    /// <summary>The guides as the build embedded them: Help.NAME.md, one a file.</summary>
    public static IEnumerable<(string File, string Text)> Embedded()
    {
        var assembly = typeof(HelpLibrary).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Help.", StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            yield return (name["Help.".Length..], reader.ReadToEnd());
        }
    }

    public static string KeyOf(string file) => Path.GetFileNameWithoutExtension(file).ToLowerInvariant();

    static (HelpFor For, string[] Sections) RuleFor(string doc, string? heading, (HelpFor For, string[] Sections) otherwise)
    {
        var at = heading is null ? -1 : Array.FindIndex(Rules, r => r.Doc == doc && heading.StartsWith(r.Heading, StringComparison.OrdinalIgnoreCase));
        return at < 0 ? otherwise : (Rules[at].For, Rules[at].Sections);
    }

    /// <summary>The library of these files. Pure, for the tests.</summary>
    public static HelpLibrary From(IEnumerable<(string File, string Text)> files) => new(files);

    HelpLibrary(IEnumerable<(string File, string Text)> files)
    {
        var guides = new List<(int Order, HelpGuide Guide)>();
        foreach (var (file, text) in files)
        {
            var key = KeyOf(file);
            var at = Array.FindIndex(Docs, d => d.Key == key);
            var docFor = at < 0 ? HelpFor.FullAdmin : Docs[at].For;
            var docSections = DocSections.GetValueOrDefault(key, []);
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var title = lines.Select(l => Heading().Match(l)).FirstOrDefault(m => m.Success && m.Groups[1].Length == 1)?.Groups[2].Value;
            title = title is null ? Path.GetFileNameWithoutExtension(file) : Markdown.Plain(title);
            var articles = new List<HelpArticle>();
            var slugs = new HashSet<string>(StringComparer.Ordinal);
            string Unique(string wanted)
            {
                var s = wanted.Length == 0 ? "article" : wanted;
                var id = s;
                for (var n = 1; !slugs.Add(id); n++) id = $"{s}-{n}";
                return id;
            }

            string? h2 = null, heading = null, under = null;
            (HelpFor For, string[] Sections) h2For = (docFor, docSections);
            var body = new List<string>();
            var bare = new List<string>();
            var fenced = false;
            void Flush()
            {
                var head = heading;
                var own = body.ToList();
                body.Clear();
                if (head is not null && head.Equals("Contents", StringComparison.OrdinalIgnoreCase)) return;
                var (f, sections) = head is null ? (docFor, docSections) : RuleFor(key, head, under is null ? (docFor, docSections) : h2For);
                /* The table of every report becomes an article a section, each for the people with that section. */
                var table = own.FindIndex(l => l.StartsWith(ReportsTable, StringComparison.Ordinal));
                if (key == "dashboard" && table >= 0)
                {
                    var end = table;
                    while (end < own.Count && own[end].StartsWith('|')) end++;
                    var rows = own.GetRange(table + 2, end - table - 2);
                    /* Without the first column: every row of an article is the one section's. */
                    var heads = Markdown.Cells(own[table]).Skip(1).ToList();
                    var top = new[] { "| " + string.Join(" | ", heads) + " |", "|" + string.Concat(heads.Select(_ => "---|")) };
                    string? persona = null;
                    var mine = new List<string>();
                    void Section()
                    {
                        if (persona is null || mine.Count == 0) return;
                        var admin = persona == AdminMenu.Persona;
                        articles.Add(new(key, Unique("reports-" + Markdown.Slug(persona)), admin ? "The Admin pages" : $"The {persona} reports", head is null ? null : TitleOf(head), [.. top, .. mine],
                            admin ? HelpFor.AnyAdmin : HelpFor.Sections, admin ? [] : [persona]) { ListsReports = !admin });
                    }
                    foreach (var row in rows)
                    {
                        var cells = Markdown.Cells(row);
                        if (cells.Count < 2) continue;
                        if (cells[0].Length > 0) { Section(); persona = Markdown.Plain(cells[0]); mine = []; }
                        if (persona is null) continue;
                        mine.Add("| " + string.Join(" | ", cells.Skip(1)) + " |");
                        _rows[HelpReader.Report(persona, Markdown.Plain(cells[1]))] = cells;
                    }
                    Section();
                    own.RemoveRange(table, end - table);
                    own.Insert(table, "Each section's reports are listed in an article of their own, for the people who have that section.");
                }
                /* A heading with nothing of its own under it: a link to it opens the first part under it. */
                if (own.All(string.IsNullOrWhiteSpace)) { if (head is not null) bare.Add(Markdown.Slug(head)); return; }
                var article = new HelpArticle(key, Unique(head is null ? "about" : Markdown.Slug(head)), head is null ? title : TitleOf(head), under is null ? null : TitleOf(under), own, f, sections);
                /* The persona articles were added first; this one reads before them. */
                var first = table >= 0 ? articles.FindIndex(a => a.Slug.StartsWith("reports-", StringComparison.Ordinal)) : -1;
                if (first >= 0) articles.Insert(first, article); else articles.Add(article);
                foreach (var slug in bare) _anchors.TryAdd($"{key}#{slug}", (article, null));
                bare.Clear();
            }

            foreach (var raw in lines)
            {
                var line = raw.TrimEnd();
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) fenced = !fenced;
                var h = fenced ? Match.Empty : Heading().Match(line);
                if (!h.Success) { body.Add(line); continue; }
                if (h.Groups[1].Length == 1) continue;   // the guide's own title
                Flush();
                heading = h.Groups[2].Value;
                if (h.Groups[1].Length == 2)
                {
                    h2 = heading;
                    under = null;
                    h2For = RuleFor(key, heading, (docFor, docSections));
                }
                else under = h2;
            }
            Flush();

            foreach (var a in articles)
            {
                _anchors.TryAdd($"{key}#{a.Slug}", (a, null));
                foreach (var l in a.Lines)
                {
                    var inner = Regex.Match(l, @"^#{4,6}\s+(.*?)\s*#*\s*$") is { Success: true } m ? m.Groups[1].Value : Markdown.LeadOf(l);
                    if (inner is not null) _anchors.TryAdd($"{key}#{Markdown.Slug(inner)}", (a, Markdown.Slug(inner)));
                }
            }
            if (articles.Count > 0)
                guides.Add((at < 0 ? int.MaxValue : at, new HelpGuide(key, title, at < 0 ? "For administrators" : Docs[at].What, articles)));
        }
        Guides = [.. guides.OrderBy(g => g.Order).ThenBy(g => g.Guide.Key, StringComparer.Ordinal).Select(g => g.Guide)];
        Articles = [.. Guides.SelectMany(g => g.Articles)];
    }

    /// <summary>Whether this person may read the article.</summary>
    public static bool Open(HelpArticle a, HelpReader r) => a.For switch
    {
        HelpFor.Everyone => true,
        HelpFor.Sections => a.Sections.Any(r.Sections.Contains),
        HelpFor.Seats => r.Seats,
        HelpFor.AnyAdmin => r.AnyAdmin,
        _ => r.FullAdmin,
    };

    /// <summary>Who an article is for, in words, for its page.</summary>
    public static string ForWhom(HelpArticle a) => a.For switch
    {
        HelpFor.Everyone => "For everyone",
        HelpFor.Sections => "For people with " + string.Join(" or ", a.Sections),
        HelpFor.Seats => "For people with Copilot Seat Management",
        HelpFor.AnyAdmin => "For administrators",
        _ => "For full administrators",
    };

    /// <summary>The guides this person has an article in, each with those articles only.</summary>
    public IReadOnlyList<HelpGuide> For(HelpReader r) =>
        [.. Guides.Select(g => g with { Articles = [.. g.Articles.Where(a => Open(a, r))] }).Where(g => g.Articles.Count > 0)];

    /// <summary>The article at an address, if this person may read it: one they may not is as one that is not there.</summary>
    public HelpArticle? Find(string? doc, string? slug, HelpReader r)
    {
        var a = Articles.FirstOrDefault(a => string.Equals(a.Doc, doc, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Slug, slug, StringComparison.OrdinalIgnoreCase));
        /* A heading with nothing of its own under it is its first part. */
        if (a is null && _anchors.TryGetValue($"{doc}#{slug}", out var to) && to.Anchor is null) a = to.Article;
        return a is not null && Open(a, r) ? a : null;
    }

    /// <summary>What the guide says of a report (what it answers, its grain, whether it names people), if it lists it.</summary>
    public IReadOnlyList<string>? Row(string section, string title) => _rows.GetValueOrDefault(HelpReader.Report(section, title));

    /// <summary>
    /// The article's lines as this person reads them: a section's list of reports holds only the reports in their
    /// menu, so one that needs a role they lack, is turned off, or is a preview they were not given is not described.
    /// </summary>
    public IReadOnlyList<string> Lines(HelpArticle a, HelpReader r)
    {
        if (!a.ListsReports) return a.Lines;
        var section = a.Sections[0];
        return [.. a.Lines.Where((l, i) => i < 2 || (Markdown.Cells(l) is { Count: > 0 } c && r.Reports.Contains(HelpReader.Report(section, Markdown.Plain(c[0])))))];
    }

    /// <summary>The reports a section's article lists, by name, as the guide has them.</summary>
    public static IReadOnlyList<string> Listed(HelpArticle a) =>
        a.ListsReports ? [.. a.Lines.Skip(2).Select(l => Markdown.Plain(Markdown.Cells(l)[0]))] : [];

    /// <summary>
    /// Where a link in an article goes for this person: a web address as it is; another guide, or a heading in one, to
    /// its article when they may read it; anything else nowhere, so it is shown as its text.
    /// </summary>
    public Func<string, string?> Links(HelpArticle from, HelpReader r) => url =>
    {
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return url;
        var hash = url.IndexOf('#');
        var file = hash < 0 ? url : url[..hash];
        var anchor = hash < 0 ? null : url[(hash + 1)..];
        if (file.Length > 0 && !file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return null;
        var doc = file.Length == 0 ? from.Doc : KeyOf(file);
        if (string.IsNullOrEmpty(anchor))
            return Guides.FirstOrDefault(g => g.Key == doc) is { } guide && guide.Articles.Any(a => Open(a, r)) ? $"{Address}/{doc}" : null;
        if (!_anchors.TryGetValue($"{doc}#{anchor}", out var to) || !Open(to.Article, r)) return null;
        return to.Anchor is null ? to.Article.Address : $"{to.Article.Address}#{to.Anchor}";
    };

    static readonly HashSet<string> Small = new(StringComparer.Ordinal)
    {
        "how", "do", "does", "i", "the", "a", "an", "to", "of", "in", "on", "is", "it", "can", "what", "my", "me", "we", "you", "this", "that",
        "are", "be", "get", "for", "and", "or", "with", "where", "why", "when", "which", "who", "from", "at", "by", "as", "there", "want", "need",
    };

    /// <summary>The words a search looks for: lower case, without the small words of a question, a plural as its singular.</summary>
    public static IReadOnlyList<string> Words(string? q) =>
        [.. Word().Matches((q ?? "").ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length > 1 && !Small.Contains(w))
            .Select(w => w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) ? w[..^1] : w).Distinct().Take(12)];

    /// <summary>
    /// The articles this person may read that answer a question, best first: every word found (in the title, the heading
    /// above, or the text), a word in the title counting most; where no article has every word, those with any.
    /// </summary>
    public IReadOnlyList<HelpHit> Search(HelpReader r, string? q, int top = 40)
    {
        var words = Words(q);
        if (words.Count == 0) return [];
        var all = new List<HelpHit>();
        var some = new List<HelpHit>();
        foreach (var a in Articles.Where(a => Open(a, r)))
        {
            var title = a.Title.ToLowerInvariant();
            var under = (a.Under ?? "").ToLowerInvariant();
            IReadOnlyList<(string Text, string Low, string? Anchor)> units = a.ListsReports
                ? [.. Lines(a, r).Skip(2).Select(l => Markdown.Plain(l.Replace('|', ' '))).Select(t => (t, t.ToLowerInvariant(), (string?)null))] : a.Units;
            int score = 0, found = 0;
            foreach (var w in words)
            {
                var n = (title.Contains(w, StringComparison.Ordinal) ? 10 : 0) + (under.Contains(w, StringComparison.Ordinal) ? 3 : 0)
                    + Math.Min(6, units.Count(u => u.Low.Contains(w, StringComparison.Ordinal)));
                if (n > 0) found++;
                score += n;
            }
            if (found == 0) continue;
            if (a.Doc == Docs[0].Key) score += 8;   // the everyday guide first, where it answers
            var best = units.Select((u, i) => (u, i, n: words.Count(w => u.Low.Contains(w, StringComparison.Ordinal)))).Where(x => x.n > 0)
                .OrderByDescending(x => x.n).ThenBy(x => x.i).Select(x => x.u).FirstOrDefault();
            var hit = new HelpHit(a, Snippet(best.Text ?? units.FirstOrDefault().Text ?? "", words), best.Anchor, score);
            (found == words.Count ? all : some).Add(hit);
        }
        return [.. (all.Count > 0 ? all : some).OrderByDescending(h => h.Score).Take(top)];
    }

    /// <summary>The articles this person may read that say these exact words, best first: for a report, by its name.</summary>
    public IReadOnlyList<HelpHit> Mentions(HelpReader r, string phrase, int top = 6)
    {
        var low = phrase.ToLowerInvariant();
        return [.. Articles.Where(a => Open(a, r) && !a.ListsReports)
            .Select(a => (a, units: a.Units.Where(u => u.Low.Contains(low, StringComparison.Ordinal)).ToList()))
            .Where(x => x.units.Count > 0)
            .Select(x => new HelpHit(x.a, Snippet(x.units[0].Text, [low]), x.units[0].Anchor, x.units.Count + (x.a.Title.Contains(phrase, StringComparison.OrdinalIgnoreCase) ? 10 : 0)))
            .OrderByDescending(h => h.Score).Take(top)];
    }

    /// <summary>
    /// The sentence of a line that has the first word found, with those after it while it is short. Whole sentences:
    /// nothing is cut, so nothing ends in an ellipsis.
    /// </summary>
    public static string Snippet(string text, IReadOnlyList<string> words, int length = 240)
    {
        if (text.Length <= length) return text;
        var low = text.ToLowerInvariant();
        var at = words.Select(w => low.IndexOf(w, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        /* A sentence starts after a full stop, a question or an exclamation mark and a space, where what follows is not
           a small letter (so "e.g. this" stays in one piece). */
        var starts = new List<int> { 0 };
        for (var i = 1; i < text.Length - 2; i++)
            if (text[i] is '.' or '?' or '!' && text[i + 1] == ' ' && !char.IsLower(text[i + 2])) starts.Add(i + 2);
        var first = starts.FindLastIndex(s => s <= at);
        var next = first + 1;
        while (next < starts.Count && starts[next] - starts[first] < length / 2) next++;
        return text[starts[first]..(next < starts.Count ? starts[next] : text.Length)].TrimEnd();
    }
}
