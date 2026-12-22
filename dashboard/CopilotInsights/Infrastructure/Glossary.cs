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

    static readonly Lazy<Catalog> Built = new(() => Parse(Embedded()));

    /// <summary>The glossary built into the dashboard.</summary>
    public static Catalog Current => Built.Value;

    /// <summary>The terms' file as the build embedded it, or null.</summary>
    public static string? Embedded()
    {
        using var stream = typeof(Glossary).Assembly.GetManifestResourceStream("Glossary.json");
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The glossary of this text (the file's). Pure, for the tests.</summary>
    public static Catalog Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new([], []);
        var raw = JsonSerializer.Deserialize<RawFile>(text, Json) ?? new RawFile();
        var sections = (raw.Sections ?? []).Select(s => new GlossarySection(s.Key ?? "", s.Name ?? "", s.What ?? "")).ToList();
        var terms = (raw.Terms ?? []).Select(t => new Term(
            t.Key ?? "", t.Name ?? "", t.Section ?? "", t.Short ?? "", t.More ?? "",
            t.Examples ?? [], [.. new[] { t.Name ?? "" }.Concat(t.Words ?? []).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            t.AlsoCalled ?? [], t.NotSameAs ?? [], string.Equals(t.Status, "proposed", StringComparison.OrdinalIgnoreCase))).ToList();
        return new(sections, terms);
    }

    /// <summary>
    /// The term a label carries: the one named (<see cref="None"/>: none), else the term one of whose words the label
    /// is, read whole (case, a plural "s", spacing and a trailing "(UTC)" or "(%)" aside). A label with more words
    /// than a term's is no match: such a page names its term.
    /// </summary>
    public static Term? For(string? key, string? label) => Current.For(key, label);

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
        readonly Dictionary<string, Term> _byKey;
        readonly Dictionary<string, Term> _byWord;

        public Catalog(IReadOnlyList<GlossarySection> sections, IReadOnlyList<Term> terms)
        {
            Sections = sections;
            Terms = terms;
            _byKey = terms.Where(t => t.Key.Length > 0).GroupBy(t => t.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            _byWord = new(StringComparer.Ordinal);
            foreach (var t in terms)
                foreach (var w in t.Words)
                    _byWord.TryAdd(Normal(w), t);
        }

        /// <summary>The term of this key, or null.</summary>
        public Term? Get(string? key) => key is null ? null : _byKey.GetValueOrDefault(key);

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
