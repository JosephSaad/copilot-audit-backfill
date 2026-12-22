using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CopilotInsights.Infrastructure;

/// <summary>A part of the glossary: a few related terms, shown and printed together.</summary>
public sealed record GlossarySection(string Key, string Name, string What);

/// <summary>
/// One word the dashboard uses, with its one meaning. Short is what the information icon shows beside the word, in
/// two lines at most; More and the examples are what the reader opens from it. Words is every label that means
/// exactly this term (its name first), so a figure, a column or a panel with one of them carries the term without
/// saying so. AlsoCalled are the words the product does not use for it, kept so a search for an old or a common word
/// finds the term. NotSameAs names the terms a reader most often takes it for.
/// </summary>
public sealed record Term(
    string Key,
    string Name,
    string Section,
    string Short,
    string More,
    IReadOnlyList<string> Examples,
    IReadOnlyList<string> Words,
    IReadOnlyList<string> AlsoCalled,
    IReadOnlyList<string> NotSameAs,
    bool Proposed)
{
    /// <summary>The term's permanent number (T-001): never changed, never given to another term.</summary>
    public string Ref { get; init; } = "";

    /// <summary>The release that first published it.</summary>
    public string Since { get; init; } = Glossary.FirstRelease;

    /// <summary>What a release changed in it, oldest first.</summary>
    public IReadOnlyList<EntryChange> Changes { get; init; } = [];
}

/// <summary>
/// One change a release made to an entry of the glossary: the field, what it said before, why, and who approved it on
/// the Glossary review. tools/dev/glossary/apply_changes.py writes it when it applies an approved change.
/// </summary>
public sealed record EntryChange(string Release, string Field, string Was, string Why, string ApprovedBy, string? ApprovedUtc, IReadOnlyList<int> FeedbackIds);

/// <summary>
/// The target a metric is held to, where the dashboard already has one: a goal administrators set by a date (Goal:
/// dash.Target's metric), or a setting the figure is judged against (Setting: a dash.Setting key, with its default).
/// Text says what it means; Where, where it is set. No one sets a target from the glossary.
/// </summary>
public sealed record MetricTarget(string? Goal, string? Setting, decimal? Default, string Unit, string Text, string Where);

/// <summary>An entry taken out of the glossary: its number stays its own, never given to another entry.</summary>
public sealed record RetiredEntry(string Kind, string Ref, string Name, string Release, string Why);

/// <summary>
/// One figure the reports show, the same wherever it is shown: what it shows, how it is calculated in plain words,
/// who is counted, over which days, and the data sources it is built from (the metric directory).
/// </summary>
public sealed record Metric(
    string Key,
    string Name,
    string Section,
    string Short,
    string Calculation,
    string Counted,
    string Days,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> Terms,
    IReadOnlyList<string> Words,
    string? Setting,
    IReadOnlyList<string> Examples,
    bool Proposed)
{
    /// <summary>The metric's permanent number (M-001).</summary>
    public string Ref { get; init; } = "";

    /// <summary>The release that first published it.</summary>
    public string Since { get; init; } = Glossary.FirstRelease;

    /// <summary>What a release changed in it, oldest first.</summary>
    public IReadOnlyList<EntryChange> Changes { get; init; } = [];

    /// <summary>The target it is held to, where the dashboard has one.</summary>
    public MetricTarget? Target { get; init; }
}

/// <summary>
/// One source of the data (the data directory): what it holds, how it is captured and from where, how often it is
/// read and how late, how far back it goes, what one record is, how long it is kept, and what it cannot tell.
/// </summary>
public sealed record GlossarySource(
    string Key,
    string Name,
    string Short,
    string Captured,
    string From,
    string Refresh,
    string History,
    string Detail,
    string Kept,
    string Limits)
{
    /// <summary>The data source's permanent number (D-01).</summary>
    public string Ref { get; init; } = "";

    /// <summary>The release that first published it.</summary>
    public string Since { get; init; } = Glossary.FirstRelease;

    /// <summary>What a release changed in it, oldest first.</summary>
    public IReadOnlyList<EntryChange> Changes { get; init; } = [];
}

/// <summary>
/// The glossary: every word a report uses, each with one meaning, so no two pages explain a word in two ways. It is
/// read from docs/glossary.json, which the build embeds (Directory.Build.targets); the weekly email, the Power BI
/// model and the Word Reporting Directory read the same file. Where the build had no file the glossary is empty and every
/// icon shows the page's own text, as before.
/// </summary>
public static partial class Glossary
{
    /// <summary>The term key that says a label is not a glossary word, though it looks like one.</summary>
    public const string None = "-";

    /// <summary>The longest Short a term may have: about two lines of an information icon's text.</summary>
    public const int ShortMax = 170;

    /// <summary>The release that first published the glossary: an entry with no "since" has been in it from then.</summary>
    public const string FirstRelease = "4.0.0";

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    static readonly Lazy<Catalog> Built = new(Load);

    /// <summary>
    /// Why the built-in glossary could not be read, or null. A file that does not parse leaves the reports working with
    /// no definitions, rather than failing every page; the tests keep the files sound, so this is a last guard.
    /// </summary>
    public static string? LoadError { get; private set; }

    static Catalog Load()
    {
        try { return Parse(Embedded(), Embedded("Metrics.json"), Embedded("Sources.json")); }
        catch (JsonException ex)
        {
            LoadError = ex.Message;
            Console.Error.WriteLine("The built-in glossary could not be read; pages show no definitions: " + ex.Message);
            return Parse(null);
        }
    }

    /// <summary>
    /// The glossary built into the dashboard. No one changes it from the dashboard: a definition changes in the
    /// product, with the reports that use it, so the two cannot disagree. Readers and the CoE propose changes instead.
    /// </summary>
    public static Catalog Current => Built.Value;

    /// <summary>A file of the glossary as the build embedded it (the terms', by default), or null.</summary>
    public static string? Embedded(string name = "Glossary.json")
    {
        using var stream = typeof(Glossary).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The glossary of these texts (the files': terms, metrics, data sources). Pure, for the tests.</summary>
    public static Catalog Parse(string? text, string? metricsText = null, string? sourcesText = null)
    {
        var metrics = string.IsNullOrWhiteSpace(metricsText) ? [] : (JsonSerializer.Deserialize<RawMetrics>(metricsText, Json)?.Metrics ?? []).Select(m => new Metric(
            m.Key ?? "", m.Name ?? "", m.Section ?? "", m.Short ?? "", m.Calculation ?? "", m.Counted ?? "", m.Days ?? "",
            m.Sources ?? [], m.Terms ?? [], [.. new[] { m.Name ?? "" }.Concat(m.Words ?? []).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            string.IsNullOrWhiteSpace(m.Setting) ? null : m.Setting, m.Examples ?? [],
            string.Equals(m.Status, "proposed", StringComparison.OrdinalIgnoreCase))
        {
            Ref = m.Ref ?? "", Since = Since(m.Since), Changes = Changes(m.Changes),
            Target = m.Target is { } x && (x.Goal is not null || x.Setting is not null)
                ? new MetricTarget(x.Goal, x.Setting, x.Default, x.Unit ?? "", x.Text ?? "", x.Where ?? "") : null,
        }).ToList();
        var sources = string.IsNullOrWhiteSpace(sourcesText) ? [] : (JsonSerializer.Deserialize<RawSources>(sourcesText, Json)?.Sources ?? []).Select(s => new GlossarySource(
            s.Key ?? "", s.Name ?? "", s.Short ?? "", s.Captured ?? "", s.From ?? "", s.Refresh ?? "", s.History ?? "", s.Detail ?? "", s.Kept ?? "", s.Limits ?? "")
        { Ref = s.Ref ?? "", Since = Since(s.Since), Changes = Changes(s.Changes) }).ToList();
        var retired = new List<RetiredEntry>();
        if (!string.IsNullOrWhiteSpace(metricsText)) retired.AddRange(Retired("metric", JsonSerializer.Deserialize<RawMetrics>(metricsText, Json)?.Retired));
        if (!string.IsNullOrWhiteSpace(sourcesText)) retired.AddRange(Retired("source", JsonSerializer.Deserialize<RawSources>(sourcesText, Json)?.Retired));
        if (string.IsNullOrWhiteSpace(text)) return new([], [], metrics, sources) { Retired = retired };
        var raw = JsonSerializer.Deserialize<RawFile>(text, Json) ?? new RawFile();
        var sections = (raw.Sections ?? []).Select(s => new GlossarySection(s.Key ?? "", s.Name ?? "", s.What ?? "")).ToList();
        var terms = (raw.Terms ?? []).Select(t => new Term(
            t.Key ?? "", t.Name ?? "", t.Section ?? "", t.Short ?? "", t.More ?? "",
            t.Examples ?? [], [.. new[] { t.Name ?? "" }.Concat(t.Words ?? []).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            t.AlsoCalled ?? [], t.NotSameAs ?? [], string.Equals(t.Status, "proposed", StringComparison.OrdinalIgnoreCase))
        { Ref = t.Ref ?? "", Since = Since(t.Since), Changes = Changes(t.Changes) }).ToList();
        retired.InsertRange(0, Retired("term", raw.Retired));
        return new(sections, terms, metrics, sources) { Retired = retired };
    }

    static string Since(string? since) => string.IsNullOrWhiteSpace(since) ? FirstRelease : since.Trim();

    static IReadOnlyList<EntryChange> Changes(List<RawChange>? changes) => [.. (changes ?? []).Select(c => new EntryChange(
        c.Release ?? "", c.Field ?? "", AsText(c.Was), c.Why ?? "", c.ApprovedBy ?? "", c.ApprovedUtc, c.FeedbackIds ?? []))];

    static IEnumerable<RetiredEntry> Retired(string kind, List<RawRetired>? retired) =>
        (retired ?? []).Select(r => new RetiredEntry(kind, r.Ref ?? "", r.Name ?? "", r.Release ?? "", r.Why ?? ""));

    /// <summary>What a field said, as text: a list (the examples) one item a line.</summary>
    static string AsText(JsonElement? e) => e switch
    {
        null => "",
        { ValueKind: JsonValueKind.Array } a => string.Join("\n", a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText())),
        { ValueKind: JsonValueKind.String } s => s.GetString() ?? "",
        { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => "",
        var x => x.Value.GetRawText(),
    };

    /// <summary>A field of an entry in words, as its history says what changed ("the meaning").</summary>
    public static string FieldMeaning(string? field) => field?.ToLowerInvariant() switch
    {
        "short" => "the meaning",
        "more" => "the longer explanation",
        "examples" => "the examples",
        "status" => "the status",
        "name" => "the name",
        "words" => "the words on reports",
        "calculation" => "how it's calculated",
        "counted" => "who is counted",
        "days" => "the days",
        "setting" => "what changes it",
        "captured" => "how it is captured",
        "from" => "where it comes from",
        "refresh" => "how fresh it is",
        "history" => "how far back it goes",
        "detail" => "what one record is",
        "kept" => "how long it is kept",
        "limits" => "what it cannot tell",
        _ => field ?? "",
    };

    /// <summary>A release's number for sorting (4.0.10 after 4.0.9); one that is not a number sorts first.</summary>
    public static Version ReleaseOrder(string release) => Version.TryParse(release, out var v) ? v : new Version(0, 0);

    /// <summary>
    /// The kind and number a search names, read the ways people type it: "M-210", "M210", "m 210", "metric 210",
    /// "T-12", "term 12", "D-03", "data source 3"; a bare number names no kind. Null when it is not a number.
    /// </summary>
    public static (string? Kind, int Number)? RefAsked(string? q)
    {
        if (string.IsNullOrWhiteSpace(q) || RefQuestion().Match(q) is not { Success: true } m) return null;
        if (!int.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || n <= 0) return null;
        var k = m.Groups[1].Value.ToLowerInvariant();
        return (k.Length == 0 ? null : k[0] == 't' ? "term" : k[0] == 'm' ? "metric" : "source", n);
    }

    [GeneratedRegex(@"^\s*(t|terms?|m|metrics?|d|data\s*sources?|sources?)?\s*[-#:.]?\s*(\d{1,4})\s*$", RegexOptions.IgnoreCase)] private static partial Regex RefQuestion();

    /// <summary>The number of a reference ("M-210": 210), or 0.</summary>
    public static int RefNumber(string? reference) =>
        reference is { Length: > 2 } r && int.TryParse(r.AsSpan(r.IndexOf('-') + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>
    /// The term a label carries: the one named (<see cref="None"/>: none), else the term one of whose words the label
    /// is, read whole (case, a plural "s", spacing and a trailing "(UTC)" or "(%)" aside). A label with more words
    /// than a term's is no match: such a page names its term.
    /// </summary>
    public static Term? For(string? key, string? label) => Current.For(key, label);

    /// <summary>The metric a figure is: the one named (<see cref="None"/>: none), else the one whose words its label is.</summary>
    public static Metric? MetricFor(string? key, string? label) => Current.MetricFor(key, label);

    /// <summary>
    /// The information icon's text for a word: the term's Short, then what the page adds for its own figure, on a line
    /// of its own. A page's text that only says the term's meaning again is not repeated. No term: the page's text.
    /// </summary>
    public static string? Tip(Term? term, string? own)
    {
        if (term is null) return own;
        if (string.IsNullOrWhiteSpace(own) || Same(own, term.Short)) return term.Short;
        return term.Short + "\n" + own.Trim();
    }

    static bool Same(string a, string b) => string.Equals(Squash(a), Squash(b), StringComparison.OrdinalIgnoreCase);
    static string Squash(string s) => Spaces().Replace(s, " ").Trim().TrimEnd('.');

    /// <summary>A label as the words compare it.</summary>
    public static string Normal(string label)
    {
        var s = Squash(Bracket().Replace(label, "")).ToLowerInvariant();
        return s.EndsWith("ies", StringComparison.Ordinal) && s.Length > 4 ? s[..^3] + "y"
            : s.EndsWith("s", StringComparison.Ordinal) && !s.EndsWith("ss", StringComparison.Ordinal) && s.Length > 3 ? s[..^1] : s;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\s*\((utc|%|\$|count|people|days)\)\s*$", RegexOptions.IgnoreCase)] private static partial Regex Bracket();

    /// <summary>The glossary's sections and terms, and the index of their words.</summary>
    public sealed class Catalog
    {
        public IReadOnlyList<GlossarySection> Sections { get; }
        public IReadOnlyList<Term> Terms { get; }
        public IReadOnlyList<Metric> Metrics { get; }
        public IReadOnlyList<GlossarySource> Sources { get; }

        /// <summary>Entries taken out of the glossary, whose numbers are never given again.</summary>
        public IReadOnlyList<RetiredEntry> Retired { get; init; } = [];

        readonly Dictionary<string, Term> _byKey;
        readonly Dictionary<string, Term> _byWord;
        readonly Dictionary<string, Metric> _metricByKey;
        readonly Dictionary<string, Metric> _metricByWord;
        readonly Dictionary<string, GlossarySource> _sourceByKey;

        public Catalog(IReadOnlyList<GlossarySection> sections, IReadOnlyList<Term> terms, IReadOnlyList<Metric>? metrics = null, IReadOnlyList<GlossarySource>? sources = null)
        {
            Sections = sections;
            Terms = terms;
            Metrics = metrics ?? [];
            Sources = sources ?? [];
            _metricByKey = Metrics.Where(m => m.Key.Length > 0).GroupBy(m => m.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            _metricByWord = new(StringComparer.Ordinal);
            foreach (var m in Metrics)
                foreach (var w in m.Words)
                    _metricByWord.TryAdd(Normal(w), m);
            _sourceByKey = Sources.Where(s => s.Key.Length > 0).GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            _byKey = terms.Where(t => t.Key.Length > 0).GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            _byWord = new(StringComparer.Ordinal);
            foreach (var t in terms)
                foreach (var w in t.Words)
                    _byWord.TryAdd(Normal(w), t);
        }

        /// <summary>The term of this key, or null.</summary>
        public Term? Get(string? key) => key is null ? null : _byKey.GetValueOrDefault(key);

        /// <summary>The metric of this key, or null.</summary>
        public Metric? Metric(string? key) => key is null ? null : _metricByKey.GetValueOrDefault(key);

        /// <summary>The data source of this key, or null.</summary>
        public GlossarySource? Source(string? key) => key is null ? null : _sourceByKey.GetValueOrDefault(key);

        /// <summary>See <see cref="Glossary.MetricFor"/>.</summary>
        public Metric? MetricFor(string? key, string? label)
        {
            if (key == None) return null;
            if (key is not null) return Metric(key);
            return string.IsNullOrWhiteSpace(label) ? null : _metricByWord.GetValueOrDefault(Normal(label));
        }

        /// <summary>The metrics of a section, in the file's order.</summary>
        public IEnumerable<Metric> MetricsIn(string section) => Metrics.Where(m => string.Equals(m.Section, section, StringComparison.OrdinalIgnoreCase));

        /// <summary>The metrics built from a data source.</summary>
        public IEnumerable<Metric> From(string source) => Metrics.Where(m => m.Sources.Contains(source, StringComparer.OrdinalIgnoreCase));

        /// <summary>See <see cref="Glossary.For"/>.</summary>
        public Term? For(string? key, string? label)
        {
            if (key == None) return null;
            if (key is not null) return Get(key);
            return string.IsNullOrWhiteSpace(label) ? null : _byWord.GetValueOrDefault(Normal(label));
        }

        /// <summary>
        /// The entries a number names (<see cref="RefAsked"/>): the term, metric or data source with it, or each kind's
        /// with it when no kind is named. Kind is term, metric or source.
        /// </summary>
        public IReadOnlyList<(string Kind, string Key)> ByRef(string? q)
        {
            if (RefAsked(q) is not { } asked) return [];
            var found = new List<(string, string)>();
            if (asked.Kind is null or "term") found.AddRange(Terms.Where(t => RefNumber(t.Ref) == asked.Number).Select(t => ("term", t.Key)));
            if (asked.Kind is null or "metric") found.AddRange(Metrics.Where(m => RefNumber(m.Ref) == asked.Number).Select(m => ("metric", m.Key)));
            if (asked.Kind is null or "source") found.AddRange(Sources.Where(d => RefNumber(d.Ref) == asked.Number).Select(d => ("source", d.Key)));
            return found;
        }

        /// <summary>The retired entries a number names, the same way.</summary>
        public IReadOnlyList<RetiredEntry> RetiredByRef(string? q) => RefAsked(q) is { } asked
            ? [.. Retired.Where(r => (asked.Kind is null || r.Kind == asked.Kind) && RefNumber(r.Ref) == asked.Number)] : [];

        /// <summary>The terms of a section, in the file's order.</summary>
        public IEnumerable<Term> In(string section) => Terms.Where(t => string.Equals(t.Section, section, StringComparison.OrdinalIgnoreCase));

        /// <summary>The terms a search finds: by name first, then by any word, an "also called" word, or the text.</summary>
        public IReadOnlyList<Term> Search(string q, int max = 12)
        {
            q = Squash(q);
            if (q.Length < 2) return [];
            bool Has(string s) => s.Contains(q, StringComparison.OrdinalIgnoreCase);
            return Terms
                .Select(t => (t, rank: Has(t.Name) ? 0 : t.Words.Any(Has) || t.AlsoCalled.Any(Has) ? 1 : Has(t.Short) || Has(t.More) ? 2 : 3))
                .Where(x => x.rank < 3).OrderBy(x => x.rank).ThenBy(x => x.t.Name, StringComparer.OrdinalIgnoreCase)
                .Take(max).Select(x => x.t).ToList();
        }
    }

    sealed class RawMetrics
    {
        public List<RawMetric>? Metrics { get; set; }
        public List<RawRetired>? Retired { get; set; }
    }

    sealed class RawSources
    {
        public List<RawSource>? Sources { get; set; }
        public List<RawRetired>? Retired { get; set; }
    }

    sealed class RawRetired
    {
        public string? Ref { get; set; }
        public string? Name { get; set; }
        public string? Release { get; set; }
        public string? Why { get; set; }
    }

    sealed class RawChange
    {
        public string? Release { get; set; }
        public string? Field { get; set; }
        public JsonElement? Was { get; set; }
        public string? Why { get; set; }
        [JsonPropertyName("approvedBy")] public string? ApprovedBy { get; set; }
        [JsonPropertyName("approvedUtc")] public string? ApprovedUtc { get; set; }
        [JsonPropertyName("feedbackIds")] public List<int>? FeedbackIds { get; set; }
    }

    sealed class RawTarget
    {
        public string? Goal { get; set; }
        public string? Setting { get; set; }
        public decimal? Default { get; set; }
        public string? Unit { get; set; }
        public string? Text { get; set; }
        public string? Where { get; set; }
    }

    sealed class RawMetric
    {
        public string? Key { get; set; }
        public string? Name { get; set; }
        public string? Section { get; set; }
        public string? Short { get; set; }
        public string? Calculation { get; set; }
        public string? Counted { get; set; }
        public string? Days { get; set; }
        public List<string>? Sources { get; set; }
        public List<string>? Terms { get; set; }
        public List<string>? Words { get; set; }
        public string? Setting { get; set; }
        public List<string>? Examples { get; set; }
        public string? Status { get; set; }
        public string? Ref { get; set; }
        public string? Since { get; set; }
        public List<RawChange>? Changes { get; set; }
        public RawTarget? Target { get; set; }
    }

    sealed class RawSource
    {
        public string? Key { get; set; }
        public string? Name { get; set; }
        public string? Short { get; set; }
        public string? Captured { get; set; }
        public string? From { get; set; }
        public string? Refresh { get; set; }
        public string? History { get; set; }
        public string? Detail { get; set; }
        public string? Kept { get; set; }
        public string? Limits { get; set; }
        public string? Ref { get; set; }
        public string? Since { get; set; }
        public List<RawChange>? Changes { get; set; }
    }

    sealed class RawFile
    {
        public List<RawSection>? Sections { get; set; }
        public List<RawTerm>? Terms { get; set; }
        public List<RawRetired>? Retired { get; set; }
    }

    sealed class RawSection
    {
        public string? Key { get; set; }
        public string? Name { get; set; }
        public string? What { get; set; }
    }

    sealed class RawTerm
    {
        public string? Key { get; set; }
        public string? Name { get; set; }
        public string? Section { get; set; }
        public string? Short { get; set; }
        public string? More { get; set; }
        public List<string>? Examples { get; set; }
        public List<string>? Words { get; set; }
        [JsonPropertyName("alsoCalled")] public List<string>? AlsoCalled { get; set; }
        [JsonPropertyName("notSameAs")] public List<string>? NotSameAs { get; set; }
        public string? Status { get; set; }
        public string? Ref { get; set; }
        public string? Since { get; set; }
        public List<RawChange>? Changes { get; set; }
    }
}
