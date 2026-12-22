using System.Net;
using CopilotInsights.Infrastructure;

namespace CopilotInsights.Data;

/// <summary>
/// Who answers for an entry of the Reporting Directory: a team or a role, set for the whole directory, a section, or
/// one entry (dash.DirectoryOwner). Owners are the organization's own, kept in its database, never in the product's
/// files; setting one changes no definition.
/// </summary>
public sealed record DirectoryOwner(string Scope, string KeyName, string Owner, string? Contact, string? UpdatedBy, DateTime UpdatedUtc);

/// <summary>The owners as one read found them, and the rule that picks an entry's: its own, then its section's, then the directory's.</summary>
public sealed class DirectoryOwners
{
    /// <summary>The longest owner and contact the table holds.</summary>
    public const int OwnerMax = 200, ContactMax = 256;

    /// <summary>The key of the owner set for the whole directory.</summary>
    public const string Whole = "*";

    public const string ScopeDirectory = "Directory", ScopeSection = "Section", ScopeEntry = "Entry";

    /// <summary>No owners: before the table is installed, or before anyone sets one.</summary>
    public static readonly DirectoryOwners Empty = new([]);

    readonly Dictionary<(string Scope, string Key), DirectoryOwner> _by = new();

    public DirectoryOwners(IEnumerable<DirectoryOwner> rows)
    {
        foreach (var r in rows) _by[(r.Scope, r.KeyName.ToUpperInvariant())] = r;
        All = _by.Values.OrderBy(r => Order(r.Scope)).ThenBy(r => r.KeyName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Every owner set, the directory's first, then the sections', then the entries'.</summary>
    public IReadOnlyList<DirectoryOwner> All { get; }

    static int Order(string scope) => scope switch { ScopeDirectory => 0, ScopeSection => 1, _ => 2 };

    /// <summary>
    /// An entry's owner and where it was set: on the entry itself (Entry), on its section (Section: terms and metrics
    /// have one, data sources none), or on the whole directory (Directory). Null when none of the three has an owner.
    /// </summary>
    public (DirectoryOwner Owner, string From)? Of(string reference, string? section)
    {
        if (reference.Length > 0 && _by.TryGetValue((ScopeEntry, reference.ToUpperInvariant()), out var e)) return (e, ScopeEntry);
        if (!string.IsNullOrEmpty(section) && _by.TryGetValue((ScopeSection, section.ToUpperInvariant()), out var s)) return (s, ScopeSection);
        if (_by.TryGetValue((ScopeDirectory, Whole), out var d)) return (d, ScopeDirectory);
        return null;
    }

    /// <summary>Where an owner was set, in words: "set for this entry", "set for the Licenses section", "set for the whole directory".</summary>
    public static string FromText(string from, string? sectionName) => from switch
    {
        ScopeEntry => "set for this entry",
        ScopeSection => $"set for the {sectionName ?? "its"} section",
        _ => "set for the whole directory",
    };

    /// <summary>
    /// The line under an entry: "Owner: the team, contact, (where it was set)". Empty when the entry has no owner, so
    /// a directory nobody has set owners for reads as before.
    /// </summary>
    public string Line(Glossary.Catalog g, string reference, string? section)
    {
        if (Of(reference, section) is not { } o) return "";
        var sectionName = section is null ? null : g.Sections.FirstOrDefault(x => string.Equals(x.Key, section, StringComparison.OrdinalIgnoreCase))?.Name;
        var contact = string.IsNullOrWhiteSpace(o.Owner.Contact) ? "" : $" · {WebUtility.HtmlEncode(o.Owner.Contact)}";
        return $"<p class=\"gowner\"><span class=\"gexl\">Owner:</span> {WebUtility.HtmlEncode(o.Owner.Owner)}{contact} <span class=\"muted\">({WebUtility.HtmlEncode(FromText(o.From, sectionName))})</span></p>";
    }

    /// <summary>The owners in the database; none before the table is installed (or where the site may not read it).</summary>
    public static async Task<DirectoryOwners> ReadAsync(Db db)
    {
        if (await db.ScalarAsync<int?>("SELECT CASE WHEN HAS_PERMS_BY_NAME(N'dash.DirectoryOwner', N'OBJECT', N'SELECT') = 1 THEN 1 END;") != 1) return Empty;
        return new(await db.QueryAsync<DirectoryOwner>("SELECT Scope, KeyName, Owner, Contact, UpdatedBy, UpdatedUtc FROM dash.DirectoryOwner;"));
    }

    /// <summary>
    /// A team or a role as a Glossary manager typed it: trimmed, one line, refused when empty or too long, and refused
    /// when it is an email address alone, since an owner is a team or a role (a mailbox goes in Contact).
    /// </summary>
    public static string CleanOwner(string? text)
    {
        var t = OneLine(text) ?? throw new ArgumentException("give the team or role that answers for these entries.");
        if (t.Length > OwnerMax) throw new ArgumentException($"keep the owner to {OwnerMax:#,0} characters; this is {t.Length:#,0}.");
        if (!t.Contains(' ') && t.Contains('@')) throw new ArgumentException("give a team or a role as the owner, so the directory still holds when people change jobs; put a shared mailbox in Contact.");
        return t;
    }

    /// <summary>A contact as typed: trimmed, one line, null when empty, refused when too long.</summary>
    public static string? CleanContact(string? text)
    {
        var t = OneLine(text);
        if (t is { Length: > ContactMax }) throw new ArgumentException($"keep the contact to {ContactMax:#,0} characters; this is {t.Length:#,0}.");
        return t;
    }

    static string? OneLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Trim();
        return t.Length == 0 ? null : t;
    }
}
