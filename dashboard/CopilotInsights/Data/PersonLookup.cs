using CopilotInsights.Infrastructure;

namespace CopilotInsights.Data;

/// <summary>Whose names a page's name box may offer as the viewer types.</summary>
public enum LookupKind
{
    /// <summary>The page has no name box.</summary>
    None,
    /// <summary>Managers with a team large enough to show, in the viewer's part of the organization.</summary>
    Managers,
    /// <summary>People with Copilot records, in the viewer's part of the organization.</summary>
    People,
    /// <summary>Everyone in the directory: for the Admin pages, where an administrator names a person to grant or check.</summary>
    Directory,
    /// <summary>
    /// Anyone in the directory with people reporting to them, whatever the viewer's own place: for Ad hoc reporting,
    /// whose role opens any manager's organization, so the box offers whom the page takes when typed in full.
    /// </summary>
    AnyManager,
    /// <summary>
    /// The people who report to the viewer, at any depth, in the directory as it stands today: for a leader choosing whom
    /// to share their organization with, who can be only one of their own people. Never through a view shared with them.
    /// </summary>
    OwnPeople,
}

public sealed record PersonMatch(string Upn, string? Name, string? Department, int PeopleBelow, string? Mail = null);

/// <summary>
/// The search behind every box that takes a person. Nothing is searched until three letters are typed, here as in
/// the browser, and a name matches where its first name or its last name begins with them: "mor" finds Avery Morgan
/// and Morgan Petrov, and not Seymour Hill. A sign-in and an email address (the directory's Mail) match from their
/// start too, so "bill" finds William Smith whose address is bill.smith@. The page's own scope and role decide who can
/// be found, as they decide who the page shows.
/// </summary>
public static class PersonLookup
{
    /// <summary>The fewest letters a search needs.</summary>
    public const int MinLetters = 3;

    /// <summary>The most names offered at once.</summary>
    public const int Most = 20;

    /// <summary>What was typed, as it is searched: trimmed, one space between words; null when under three letters or digits.</summary>
    public static string? Term(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed)) return null;
        var t = string.Join(' ', typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length > 100) t = t[..100];
        return t.Count(char.IsLetterOrDigit) >= MinLetters ? t : null;
    }

    /// <summary>The term with LIKE's own characters made literal, for ESCAPE '\'.</summary>
    public static string Escape(string term) => term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    /// <summary>
    /// Whether a name matches: a word of it begins with the term (a first name, a last name, either part of "Last,
    /// First"), or the whole name does when the term is more than one word. The rule the SQL below applies, here for
    /// the tests.
    /// </summary>
    public static bool Matches(string? name, string term) =>
        !string.IsNullOrWhiteSpace(name) &&
        (name.StartsWith(term, StringComparison.OrdinalIgnoreCase) || name.Contains(" " + term, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a person matches: by their name (<see cref="Matches(string?, string)"/>), or their sign-in or email address from its start.</summary>
    public static bool Matches(string? name, string upn, string? mail, string term) =>
        Matches(name, term) || upn.StartsWith(term, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrWhiteSpace(mail) && mail.StartsWith(term, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The line under a name in the list offered: the department and the email address (else the sign-in), so the
    /// reader sees why a name matched what was typed, and for a manager the size of the team.
    /// </summary>
    public static string Detail(PersonMatch p, bool team) =>
        string.Join(" · ", new[] { p.Department, string.IsNullOrWhiteSpace(p.Mail) ? p.Upn : p.Mail,
            team ? $"{p.PeopleBelow:#,0} {(p.PeopleBelow == 1 ? "person" : "people")}" : null }.Where(x => !string.IsNullOrWhiteSpace(x)));

    /// <summary>What a match is offered as: the name, the department, and for a manager the size of the team.</summary>
    public static string Label(PersonMatch p, bool team) =>
        (p.Name ?? p.Upn) + (string.IsNullOrWhiteSpace(p.Department) ? "" : ", " + p.Department) +
        (team ? $" ({p.PeopleBelow:#,0} {(p.PeopleBelow == 1 ? "person" : "people")})" : "");

    /// <summary>Whether a kind offers managers, so each is offered with the size of their team.</summary>
    public static bool OffersManagers(LookupKind kind) => kind is LookupKind.Managers or LookupKind.AnyManager;

    public static async Task<List<PersonMatch>> FindAsync(Db db, ReportContext c, LookupKind kind, string? typed)
    {
        if (kind == LookupKind.None || Term(typed) is not { } term) return [];
        var e = Escape(term);
        var args = c.Args(new { starts = e + "%", word = "% " + e + "%" });
        /* The email address, where the directory from Active Directory is loaded: an address can differ from the name
           (bill.smith@ for William Smith) and from the sign-in. Read by its index, from the start of the address. Only
           where the site's account may read the table: the dashboard's install grants it only if the table was there,
           and without it a search by name still works. */
        var directory = await db.ScalarAsync<int?>("SELECT HAS_PERMS_BY_NAME(N'audit.UserDirectory', N'OBJECT', N'SELECT');") == 1;
        var Named = @"({0} LIKE @starts ESCAPE '\' OR {0} LIKE @word ESCAPE '\' OR {1} LIKE @starts ESCAPE '\'"
            + (directory ? @" OR {1} IN (SELECT ud.UserPrincipalName FROM audit.UserDirectory AS ud WHERE ud.Mail LIKE @starts ESCAPE '\')" : "") + ")";
        string Mail(string upn) => directory
            ? $"(SELECT TOP (1) ud.Mail FROM audit.UserDirectory AS ud WHERE ud.UserPrincipalName = {upn}) AS Mail"
            : "CAST(NULL AS NVARCHAR(256)) AS Mail";
        return kind switch
        {
            LookupKind.People => await db.QueryAsync<PersonMatch>($@"
SELECT TOP ({Most}) du.UserPrincipalName AS Upn, du.DisplayName AS Name, du.Department, 0 AS PeopleBelow, {Mail("du.UserPrincipalName")}
FROM bi.DimUser AS du {c.Scope("du.UserKey")}
WHERE du.UserKey > 1 AND {string.Format(Named, "du.DisplayName", "du.UserPrincipalName")}
ORDER BY du.DisplayName, du.UserPrincipalName;", args),
            LookupKind.Managers => await db.QueryAsync<PersonMatch>($@"
SELECT TOP ({Most}) p.Upn, p.DisplayName AS Name, p.Department, p.PeopleBelow, {Mail("p.Upn")}
FROM dash.Person AS p {c.PersonScope("p.Upn")}
WHERE p.PeopleBelow > 0 AND p.PeopleBelow + 1 >= @minGroup AND {string.Format(Named, "p.DisplayName", "p.Upn")}
ORDER BY p.DisplayName, p.Upn;", args),
            LookupKind.OwnPeople when c.Viewer.Upn is null => [],
            /* The closure's key alone (the viewer, then each person under them; the viewer's own row is the one whose
               person is the viewer), so a leader of the whole company is read in one range of the key with no lookups. */
            LookupKind.OwnPeople => await db.QueryAsync<PersonMatch>($@"
SELECT TOP ({Most}) p.Upn, p.DisplayName AS Name, p.Department, p.PeopleBelow, {Mail("p.Upn")}
FROM dash.OrgClosure AS oc
JOIN dash.Person AS p ON p.Upn = oc.DescendantUpn
WHERE oc.AncestorUpn = @me AND oc.DescendantUpn <> @me AND {string.Format(Named, "p.DisplayName", "p.Upn")}
ORDER BY p.DisplayName, p.Upn;", c.Args(new { starts = e + "%", word = "% " + e + "%", me = c.Viewer.Upn })),
            LookupKind.AnyManager => await db.QueryAsync<PersonMatch>($@"
SELECT TOP ({Most}) p.Upn, p.DisplayName AS Name, p.Department, p.PeopleBelow, {Mail("p.Upn")}
FROM dash.Person AS p
WHERE p.PeopleBelow > 0 AND {string.Format(Named, "p.DisplayName", "p.Upn")}
ORDER BY p.DisplayName, p.Upn;", args),
            _ => await db.QueryAsync<PersonMatch>($@"
SELECT TOP ({Most}) p.Upn, p.DisplayName AS Name, p.Department, p.PeopleBelow, {Mail("p.Upn")}
FROM dash.Person AS p
WHERE {string.Format(Named, "p.DisplayName", "p.Upn")}
ORDER BY p.DisplayName, p.Upn;", args),
        };
    }
}
