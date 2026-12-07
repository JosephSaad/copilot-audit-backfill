using CopilotInsights.Infrastructure;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;

namespace CopilotInsights.Pages.Admin;

/* ---- Access › Rules: the message for people without access ------------------------------------- */

/// <summary>
/// The words a person without access reads, in the administrator's own words (<see cref="NoAccessMessage"/>): a heading,
/// a message, and whether the administrators are named with it. A setting like the others on Rules, saved by whoever may
/// change them (the Access part, not Profiles), audited, and blank for the standard wording.
/// </summary>
public sealed partial class AccessModel
{
    /// <summary>The form, and the message as it shows now on the start page, with the administrators' names it shows.</summary>
    async Task BuildNoAccessAsync(IReadOnlyDictionary<string, string?> set)
    {
        var own = NoAccessMessage.From(set);
        var form = Form("noaccess",
            $"<label>Heading<input type=\"text\" name=\"{NoAccessMessage.HeadingSetting}\" value=\"{E(own.Heading)}\" size=\"60\" maxlength=\"{NoAccessMessage.MaxHeading}\"/>{FieldTip(NoAccessMessage.HeadingSetting, "Heading")}</label>" +
            $"<label class=\"quote\">Message<textarea name=\"{NoAccessMessage.BodySetting}\" rows=\"6\" cols=\"80\" maxlength=\"{NoAccessMessage.MaxBody}\">{E(own.Body)}</textarea>{FieldTip(NoAccessMessage.BodySetting, "Message")}</label>" +
            $"<label class=\"check\"><input type=\"checkbox\" name=\"{NoAccessMessage.AdminsSetting}\" value=\"1\"{(own.ShowAdministrators ? " checked" : "")}/> Name the administrators with it{FieldTip(NoAccessMessage.AdminsSetting, "Name the administrators with it")}</label>" +
            Button("Save message"));
        /* As the start page shows it to someone with nothing granted, from what is saved: the standard wording until a heading or message is. */
        IReadOnlyList<string> names = own.ShowAdministrators ? await AdministratorsAsync() : [];
        var preview = $"<p class=\"sub\">{(own.Custom ? "Saved, a person with no access sees this on the start page:" : "Nothing is set, so a person with no access sees the standard wording on the start page:")}</p>" +
            $"<div class=\"denied\"><b>{E(own.Heading ?? NoAccessMessage.StandardHeading)}</b> " +
            (own.Body is null && !own.Custom ? E(NoAccessMessage.StandardBody) : ((HtmlString)NoAccessMessage.Html(own.Body ?? NoAccessMessage.StandardBody)).Value) +
            (names.Count > 0 ? $"<p>The dashboard's administrators: {E(string.Join(", ", names))}.</p>" : "") + "</div>";
        Panels.Add(new("Message for people without access", new HtmlString(form + preview),
            "Your own words for people without access. On the start page they replace the standard wording for a person signed in with nothing granted. " +
            "On a report, an Admin page or a Copilot Seat Management page that refuses someone, they follow the reason the page gives, which stays. " +
            "Plain text: each line is a paragraph, and https:// and email addresses become links. Empty both boxes and save to go back to the standard wording. " +
            "A change shows on the next page, on every web server, and is recorded in the audit log."));
    }

    /// <summary>The message for people without access: its heading, its words and whether the administrators are named. Both empty: the standard wording.</summary>
    public Task<IActionResult> OnPostNoAccessAsync(string? NoAccessHeading, string? NoAccessBody, string? NoAccessAdmins) => AdminChangeAsync(async () =>
    {
        var values = NoAccessMessage.ToSettings(NoAccessHeading, NoAccessBody, NoAccessAdmins is not null);
        var before = await S.Settings.AllAsync();
        var was = NoAccessMessage.From(before).Custom;
        /* Written as they are, not trimmed: a long message is kept across rows, and a row may start or end with a space. */
        var changed = values.Where(kv => before.GetValueOrDefault(kv.Key) != kv.Value).ToList();
        foreach (var (name, value) in changed)
            await Db.ExecuteAsync(@"
UPDATE dash.Setting SET Value = @v, UpdatedBy = @by, UpdatedUtc = SYSUTCDATETIME() WHERE Name = @n;
IF @@ROWCOUNT = 0 INSERT INTO dash.Setting (Name, Value, UpdatedBy) VALUES (@n, @v, @by);", new { n = name, v = value, by = Viewer.Upn ?? Viewer.WindowsName });
        S.Settings.Invalidate();
        var now = NoAccessMessage.From(values).Custom;
        return changed.Count == 0 ? "The message for people without access is unchanged."
            : now ? "The message for people without access is saved. It shows from the next page."
            : was ? "People without access see the standard wording again."
            : "Saved. People without access see the standard wording until a heading or a message is written.";
    });
}
