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
    bool Proposed);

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
    bool Proposed);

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
    string Limits);

/// <summary>
/// A Glossary manager's wording of one field of an entry, in place of the product's (Admin › Glossary). Subject is
/// Term, Metric or Source; Field is the entry's field by name (Short, More, Examples, Status, Calculation, ...), and
/// Examples are one to a line. Which labels an entry is tied to, and how a metric is calculated, are never edited.
/// </summary>
public sealed record GlossaryEdit(string Subject, string Key, string Field, string Text);

/// <summary>
/// The glossary: every word a report uses, each with one meaning, so no two pages explain a word in two ways. It is
/// read from docs/glossary.json, which the build embeds (Directory.Build.targets); the weekly email, the Power BI
/// model and the printed glossary read the same file. Where the build had no file the glossary is empty and every
/// icon shows the page's own text, as before.
/// </summary>
public static partial class Glossary
{
    /// <summary>The term key that says a label is not a glossary word, though it looks like one.</summary>
    public const string None = "-";

    /// <summary>The longest Short a term may have: about two lines of an information icon's text.</summary>
    public const int ShortMax = 170;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    static readonly Lazy<Catalog> Built = new(() => Parse(Embedded(), Embedded("Metrics.json"), Embedded("Sources.json")));

    static volatile Catalog? _edited;

    /// <summary>The glossary as the reports show it: the product's, with the Glossary managers' wording laid over it.</summary>
    public static Catalog Current => _edited ?? Built.Value;

    /// <summary>The glossary as the product ships it, before any Glossary manager's wording.</summary>
    public static Catalog Product => Built.Value;

    /// <summary>
    /// Lays these edits over the product's glossary, for every page from now on (the edits as stored, read again when
    /// they change). An edit of an entry or a field that no longer exists is left out.
    /// </summary>
    public static void Apply(IReadOnlyList<GlossaryEdit> edits) => _edited = edits.Count == 0 ? null : Product.With(edits);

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
            string.Equals(m.Status, "proposed", StringComparison.OrdinalIgnoreCase))).ToList();
        var sources = string.IsNullOrWhiteSpace(sourcesText) ? [] : (JsonSerializer.Deserialize<RawSources>(sourcesText, Json)?.Sources ?? []).Select(s => new GlossarySource(
            s.Key ?? "", s.Name ?? "", s.Short ?? "", s.Captured ?? "", s.From ?? "", s.Refresh ?? "", s.History ?? "", s.Detail ?? "", s.Kept ?? "", s.Limits ?? "")).ToList();
        if (string.IsNullOrWhiteSpace(text)) return new([], [], metrics, sources);
        var raw = JsonSerializer.Deserialize<RawFile>(text, Json) ?? new RawFile();
        var sections = (raw.Sections ?? []).Select(s => new GlossarySection(s.Key ?? "", s.Name ?? "", s.What ?? "")).ToList();
        var terms = (raw.Terms ?? []).Select(t => new Term(
            t.Key ?? "", t.Name ?? "", t.Section ?? "", t.Short ?? "", t.More ?? "",
            t.Examples ?? [], [.. new[] { t.Name ?? "" }.Concat(t.Words ?? []).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            t.AlsoCalled ?? [], t.NotSameAs ?? [], string.Equals(t.Status, "proposed", StringComparison.OrdinalIgnoreCase))).ToList();
        return new(sections, terms, metrics, sources);
    }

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

        /// <summary>This glossary with the edits' wording in place of its own (see <see cref="GlossaryEdit"/>).</summary>
        public Catalog With(IReadOnlyList<GlossaryEdit> edits)
        {
            string? Of(string subject, string key, string field) =>
                edits.LastOrDefault(e => string.Equals(e.Subject, subject, StringComparison.OrdinalIgnoreCase) && string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(e.Field, field, StringComparison.OrdinalIgnoreCase))?.Text;
            static IReadOnlyList<string> Lines(string s) => [.. s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            var terms = Terms.Select(t => t with
            {
                Short = Of("Term", t.Key, "Short") ?? t.Short,
                More = Of("Term", t.Key, "More") ?? t.More,
                Examples = Of("Term", t.Key, "Examples") is { } x ? Lines(x) : t.Examples,
                Proposed = Of("Term", t.Key, "Status") is { } s ? string.Equals(s, "proposed", StringComparison.OrdinalIgnoreCase) : t.Proposed,
            }).ToList();
            var metrics = Metrics.Select(m => m with
            {
                Short = Of("Metric", m.Key, "Short") ?? m.Short,
                Calculation = Of("Metric", m.Key, "Calculation") ?? m.Calculation,
                Counted = Of("Metric", m.Key, "Counted") ?? m.Counted,
                Days = Of("Metric", m.Key, "Days") ?? m.Days,
                Examples = Of("Metric", m.Key, "Examples") is { } x ? Lines(x) : m.Examples,
                Proposed = Of("Metric", m.Key, "Status") is { } s ? string.Equals(s, "proposed", StringComparison.OrdinalIgnoreCase) : m.Proposed,
            }).ToList();
            var sources = Sources.Select(d => d with
            {
                Short = Of("Source", d.Key, "Short") ?? d.Short,
                Captured = Of("Source", d.Key, "Captured") ?? d.Captured,
                From = Of("Source", d.Key, "From") ?? d.From,
                Refresh = Of("Source", d.Key, "Refresh") ?? d.Refresh,
                History = Of("Source", d.Key, "History") ?? d.History,
                Detail = Of("Source", d.Key, "Detail") ?? d.Detail,
                Kept = Of("Source", d.Key, "Kept") ?? d.Kept,
                Limits = Of("Source", d.Key, "Limits") ?? d.Limits,
            }).ToList();
            return new(Sections, terms, metrics, sources);
        }

        /// <summary>The fields a Glossary manager may word, by subject (see <see cref="GlossaryEdit"/>).</summary>
        public static readonly IReadOnlyDictionary<string, string[]> Editable = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Term"] = ["Short", "More", "Examples", "Status"],
            ["Metric"] = ["Short", "Calculation", "Counted", "Days", "Examples", "Status"],
            ["Source"] = ["Short", "Captured", "From", "Refresh", "History", "Detail", "Kept", "Limits"],
        };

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
    }

    sealed class RawSources
    {
        public List<RawSource>? Sources { get; set; }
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
    }

    sealed class RawFile
    {
        public List<RawSection>? Sections { get; set; }
        public List<RawTerm>? Terms { get; set; }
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
    }
}
