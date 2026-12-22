using System.Text.RegularExpressions;

namespace CopilotInsights.Infrastructure;

/// <summary>A question or suggestion someone sent about a glossary entry, as dash.GlossaryFeedback keeps it.</summary>
public sealed class GlossaryNote
{
    public int FeedbackId { get; set; }
    public string Subject { get; set; } = "Term";
    public string EntryKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public string? PagePath { get; set; }
    public string Upn { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public string Status { get; set; } = "";
    public string? Reply { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedUtc { get; set; }
    public string? ChangedInRelease { get; set; }
    public int TotalRows { get; set; }
}

/// <summary>
/// One entry of the glossary a reader can vote on or ask about: a term (what a word means), a metric (how a figure is
/// worked out) or a data source (where the data comes from). Href opens it on the Glossary page; Group is the part of
/// the glossary it is listed under (a term's section), or null.
/// </summary>
public sealed record GlossaryEntry(string Subject, string Key, string Name, string Href, string? Group);

/// <summary>
/// What readers tell the owner about the glossary: whether an entry's meaning was clear (one vote a person an entry:
/// Useful, Not useful or Vague), and questions and suggestions (a question, a better definition, more explanation or
/// an example). An entry is a term, a metric or a data source (<see cref="Subjects"/>). Anyone signed in may send them,
/// from an entry in "Terms on this page" or on the Glossary page; the definitions stay fixed in the product, and an
/// administrator reads what was sent on Admin › Glossary feedback, answers it, and decides what changes in a release.
/// The rules here are pure, for the tests; the reads and writes take the page's <see cref="Db"/>.
/// </summary>
public static partial class GlossaryFeedback
{
    /// <summary>The shortest and longest text a person may send, after trimming.</summary>
    public const int TextMin = 3, TextMax = 2000;

    /// <summary>The longest reply an administrator may write.</summary>
    public const int ReplyMax = 2000;

    /// <summary>How many questions and suggestions one person may send in a day (the last 24 hours).</summary>
    public const int PerDay = 20;

    /// <summary>How many votes one person may cast or change in a day, on one web server: far more than reading needs.</summary>
    public const int VotesPerDay = 300;

    /// <summary>The longest page address kept with a question.</summary>
    public const int PathMax = 400;

    /// <summary>The longest release name an administrator may give.</summary>
    public const int ReleaseMax = 20;

    /// <summary>The longest entry key kept.</summary>
    public const int KeyMax = 80;

    /// <summary>What an entry is, as stored, with its name one at a time and many at once.</summary>
    public static readonly IReadOnlyList<(string Value, string Label, string Many)> Subjects =
    [
        ("Term", "Term", "Terms"),
        ("Metric", "Metric", "Metrics"),
        ("Source", "Data source", "Data sources"),
    ];

    /// <summary>What a person may send, as stored, with what the form offers and what the list calls it.</summary>
    public static readonly IReadOnlyList<(string Value, string Offer, string Label)> Kinds =
    [
        ("Question", "A question", "Question"),
        ("Definition", "A better definition", "Better definition"),
        ("Explanation", "More explanation", "More explanation"),
        ("Example", "An example", "Example"),
    ];

    /// <summary>Where a question or suggestion stands, as stored, with its name and what it means to the person who sent it.</summary>
    public static readonly IReadOnlyList<(string Value, string Label, string Means)> Statuses =
    [
        ("New", "New", "Sent, and not read yet."),
        ("Reviewing", "Being reviewed", "The glossary's owner is looking at it."),
        ("WillChange", "Will change", "The glossary will change: the new wording comes in a later release."),
        ("Answered", "Answered", "Answered: the reply is beside it."),
        ("Declined", "Kept as it is", "The definition stays as it is: the reply says why."),
        ("Done", "Changed", "The glossary was changed."),
    ];

    /// <summary>The statuses that still wait for the owner: what "open" counts.</summary>
    public static readonly IReadOnlyList<string> Open = ["New", "Reviewing", "WillChange"];

    /// <summary>The votes an entry can be given, as stored, with their names.</summary>
    public static readonly IReadOnlyList<(string Value, string Label)> Ratings =
    [
        ("Useful", "Useful"),
        ("NotUseful", "Not useful"),
        ("Vague", "Vague"),
    ];

    /// <summary>The question the vote answers, under each entry.</summary>
    public const string RateQuestion = "Was this clear?";

    /// <summary>The link that opens the form, under each entry.</summary>
    public const string AskLink = "Ask a question or suggest a change";

    /// <summary>What the person is told once a question or suggestion is saved.</summary>
    public const string Sent = "Sent. You'll see the answer on the Glossary page.";

    /// <summary>What the person is told once they voted.</summary>
    public const string Thanks = "Thank you. This helps us make the glossary clearer.";

    /// <summary>What the person is told after a vote that says the meaning did not help.</summary>
    public const string ThanksTellUs = "Thank you. Tell us what would make it clearer, if you like.";

    /// <summary>What the person is told when they take their vote back.</summary>
    public const string TakenBack = "Your vote is taken back.";

    /// <summary>The information icons of the form's two fields.</summary>
    public const string KindTip = "What you are sending: a question about it, a definition you find clearer, a request for more explanation, or an example from your own work.";
    public const string TextTip = "In your own words, 3 to 2,000 characters. The glossary's owner reads it and answers on the Glossary page, under Your questions and suggestions.";

    /// <summary>The name of a subject, kind, status or vote as the pages show it; the stored value where it is not one.</summary>
    public static string SubjectLabel(string? subject) => Subjects.FirstOrDefault(s => s.Value == subject).Label ?? subject ?? "";
    public static string KindLabel(string? kind) => Kinds.FirstOrDefault(k => k.Value == kind).Label ?? kind ?? "";
    public static string StatusLabel(string? status) => Statuses.FirstOrDefault(s => s.Value == status).Label ?? status ?? "";
    public static string StatusMeans(string? status) => Statuses.FirstOrDefault(s => s.Value == status).Means ?? "";
    public static string RatingLabel(string? rating) => Ratings.FirstOrDefault(r => r.Value == rating).Label ?? rating ?? "";

    /// <summary>The stored value of a subject: Term where none is given; null where it is none of them.</summary>
    public static string? Subject(string? value) => string.IsNullOrWhiteSpace(value) ? "Term"
        : Subjects.Select(s => s.Value).FirstOrDefault(s => string.Equals(s, value.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The stored value of a kind, status or vote given in any case; null where it is none of them.</summary>
    public static string? Kind(string? value) => Kinds.Select(k => k.Value).FirstOrDefault(k => string.Equals(k, value?.Trim(), StringComparison.OrdinalIgnoreCase));
    public static string? Status(string? value) => Statuses.Select(s => s.Value).FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
    public static string? Rating(string? value) => Ratings.Select(r => r.Value).FirstOrDefault(r => string.Equals(r, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The kind the form starts at after a vote: Vague asks for more explanation, Not useful for a better definition.
    /// Null after Useful, when no form is offered.
    /// </summary>
    public static string? KindAfter(string? rating) => Rating(rating) switch { "Vague" => "Explanation", "NotUseful" => "Definition", _ => null };

    /// <summary>Where the Glossary page shows a term.</summary>
    public static string TermHref(Term t) => $"/glossary/{Uri.EscapeDataString(t.Section)}#term-{Uri.EscapeDataString(t.Key)}";

    /// <summary>A term as an entry.</summary>
    public static GlossaryEntry Of(Term t) => new("Term", t.Key, t.Name, TermHref(t), t.Section);

    /// <summary>
    /// The entry of this subject and key in the glossary built into the dashboard, or null where it has none: what a
    /// vote or a question must name. Metrics and data sources are found the same way once the glossary carries them.
    /// </summary>
    public static GlossaryEntry? Find(string? subject, string? key) => Find(Glossary.Current, subject, key);

    /// <summary>The same, in a given glossary. Pure, for the tests.</summary>
    public static GlossaryEntry? Find(Glossary.Catalog g, string? subject, string? key)
    {
        var k = key?.Trim();
        if (string.IsNullOrEmpty(k) || k.Length > KeyMax) return null;
        return Subject(subject) switch
        {
            "Term" => g.Get(k) is { } t ? Of(t) : null,
            /* TODO: metrics (Glossary.Current.Metric(key)) and data sources (Glossary.Current.Source(key)) once the glossary reads them. */
            _ => null,
        };
    }

    /// <summary>Every entry of the glossary, terms first, for the list of entries by rating.</summary>
    public static IReadOnlyList<GlossaryEntry> All(Glossary.Catalog g) => [.. g.Terms.Select(Of)];

    /// <summary>
    /// A question or suggestion checked before it is saved: the entry known to the glossary, the kind one of the four,
    /// the text 3 to 2,000 characters once trimmed. Returns what the person is told when it is refused, else null with
    /// the values as they are saved.
    /// </summary>
    public static string? Check(Glossary.Catalog glossary, string? subject, string? key, string? kind, string? text, out (GlossaryEntry Entry, string Kind, string Text) clean)
    {
        clean = (null!, "", "");
        if (Find(glossary, subject, key) is not { } e) return "That is not in the glossary. Open it again and send it from there.";
        if (Kind(kind) is not { } k) return "Choose what you are sending: a question, a better definition, more explanation or an example.";
        var body = (text ?? "").Replace("\r\n", "\n").Trim();
        if (body.Length < TextMin) return $"Write at least {TextMin} characters.";
        if (body.Length > TextMax) return $"Keep it to {TextMax:#,0} characters; this is {body.Length:#,0}.";
        clean = (e, k, body);
        return null;
    }

    /// <summary>What a person is told when they have sent the day's most.</summary>
    public static string TooMany => $"You have sent {PerDay} questions and suggestions in the last day, the most we take in a day. Thank you: please send this one tomorrow.";

    /// <summary>What a person is told when they have voted the day's most.</summary>
    public static string TooManyVotes => $"You have voted {VotesPerDay} times in the last day, the most we take in a day. Please try again tomorrow.";

    /// <summary>
    /// The page a question was sent from, kept to help the owner see where the word confused someone: a path of this
    /// site only (no address of another site, no query), at most 400 characters. Null where it is none.
    /// </summary>
    public static string? CleanPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var p = path.Trim();
        var q = p.IndexOfAny(['?', '#']);
        if (q >= 0) p = p[..q];
        if (!p.StartsWith('/') || p.StartsWith("//", StringComparison.Ordinal) || p.Contains('\\') || p.Any(char.IsControl)) return null;
        return p.Length > PathMax ? p[..PathMax] : p;
    }

    /// <summary>
    /// The release an administrator says a definition changed in: empty for none, else up to four numbers with dots
    /// (4.0.1). Returns what they are told when it is refused, else null with the value as saved.
    /// </summary>
    public static string? CheckRelease(string? release, out string? clean)
    {
        clean = string.IsNullOrWhiteSpace(release) ? null : release.Trim().TrimStart('v', 'V');
        if (clean is null) return null;
        return clean.Length <= ReleaseMax && ReleaseShape().IsMatch(clean) ? null : "write the release as its number, such as 4.0.1.";
    }

    [GeneratedRegex(@"^\d{1,4}(\.\d{1,4}){1,3}$")] private static partial Regex ReleaseShape();

    /// <summary>
    /// The share of an entry's votes that say its meaning did not help (Not useful or Vague), from 0 to 1; null with no
    /// votes. What "worst first" sorts by.
    /// </summary>
    public static double? Unclear(int useful, int notUseful, int vague)
    {
        var all = useful + notUseful + vague;
        return all == 0 ? null : (notUseful + vague) / (double)all;
    }

    /// <summary>An entry's votes and questions, as Admin › Glossary feedback lists them.</summary>
    public sealed record Score(GlossaryEntry Entry, int Useful, int NotUseful, int Vague, int Open, int All)
    {
        public int Votes => Useful + NotUseful + Vague;
        public double? Unclear => GlossaryFeedback.Unclear(Useful, NotUseful, Vague);
    }

    /// <summary>
    /// Entries worst first: the largest share of votes saying the meaning did not help, then the most such votes, then
    /// the most open questions, then by name. Entries nobody voted on come last, those with open questions first among them.
    /// </summary>
    public static IReadOnlyList<Score> WorstFirst(IEnumerable<Score> scores) =>
        [.. scores.OrderBy(s => s.Votes == 0 ? 1 : 0).ThenByDescending(s => s.Unclear ?? -1).ThenByDescending(s => s.NotUseful + s.Vague)
                  .ThenByDescending(s => s.Open).ThenBy(s => s.Entry.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>How a vote is named in the panel's list of the person's votes: subject and key, as "Term:licensed".</summary>
    public static string VoteKey(string subject, string key) => subject + ":" + key;

    /* ---- reads and writes ---------------------------------------------------------------------- */

    /// <summary>How many questions and suggestions this person sent in the last 24 hours.</summary>
    public static Task<int> SentLastDayAsync(Db db, string upn) =>
        db.ScalarAsync<int>("SELECT COUNT(*) FROM dash.GlossaryFeedback WHERE Upn = @upn AND CreatedUtc >= DATEADD(DAY, -1, SYSUTCDATETIME());", new { upn });

    /// <summary>Saves a question or suggestion as New, and returns its number.</summary>
    public static Task<int> AddAsync(Db db, GlossaryEntry entry, string kind, string text, string? page, string upn) =>
        db.ScalarAsync<int>(@"
INSERT INTO dash.GlossaryFeedback (Subject, EntryKey, Kind, Text, PagePath, Upn)
OUTPUT inserted.FeedbackId
VALUES (@subject, @key, @kind, @text, @page, @upn);", new { subject = entry.Subject, key = entry.Key, kind, text, page, upn });

    /// <summary>
    /// A vote: the person's vote on the entry set to this one, or taken back where it already was this one. Returns their
    /// vote now (null: none).
    /// </summary>
    public static Task<string?> RateAsync(Db db, GlossaryEntry entry, string rating, string upn) =>
        db.ScalarAsync<string?>(@"
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @was VARCHAR(10) = (SELECT Rating FROM dash.GlossaryRating WITH (UPDLOCK, HOLDLOCK) WHERE Subject = @subject AND EntryKey = @key AND Upn = @upn);
IF @was = @rating
    DELETE FROM dash.GlossaryRating WHERE Subject = @subject AND EntryKey = @key AND Upn = @upn;
ELSE IF @was IS NULL
    INSERT INTO dash.GlossaryRating (Subject, EntryKey, Upn, Rating) VALUES (@subject, @key, @upn, @rating);
ELSE
    UPDATE dash.GlossaryRating SET Rating = @rating, UpdatedUtc = SYSUTCDATETIME() WHERE Subject = @subject AND EntryKey = @key AND Upn = @upn;
COMMIT;
SELECT CASE WHEN @was = @rating THEN NULL ELSE @rating END;", new { subject = entry.Subject, key = entry.Key, rating, upn });

    /// <summary>The person's votes, by <see cref="VoteKey"/>.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> VotesOfAsync(Db db, string upn) =>
        (await db.QueryAsync<(string Subject, string EntryKey, string Rating)>("SELECT Subject, EntryKey, Rating FROM dash.GlossaryRating WHERE Upn = @upn;", new { upn }))
            .ToDictionary(x => VoteKey(x.Subject, x.EntryKey), x => x.Rating, StringComparer.OrdinalIgnoreCase);

    /// <summary>The questions and suggestions the person sent, newest first.</summary>
    public static Task<List<GlossaryNote>> MineAsync(Db db, string upn) =>
        db.QueryAsync<GlossaryNote>(@"
SELECT TOP (200) FeedbackId, Subject, EntryKey, Kind, Text, PagePath, Upn, CreatedUtc, Status, Reply, ReviewedUtc, ChangedInRelease
FROM dash.GlossaryFeedback WHERE Upn = @upn ORDER BY CreatedUtc DESC, FeedbackId DESC;", new { upn });
}
