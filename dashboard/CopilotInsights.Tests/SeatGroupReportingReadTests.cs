using Governance.Application.Queries;
using Governance.Web.Infrastructure;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Seat groups shows a Microsoft group for reporting's last read by the job server (audit.MicrosoftGroup), which the
/// seat read never reads, so the page no longer says "Not read yet" of a group the night has read.
/// </summary>
public class SeatGroupReportingReadTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path])).Replace("\r\n", "\n");
        throw new FileNotFoundException(string.Join('/', path));
    }

    static readonly Guid Engineering = Guid.Parse("6f1c2a9e-4b7d-4e21-9a3c-1d2e3f4a5b6c");
    static readonly DateTime Night = new(2026, 12, 10, 2, 13, 40, DateTimeKind.Utc);

    static MicrosoftGroupReads.Read Read(Guid id, string name, int members, DateTime? read, DateTime loaded, string? note = null) =>
        new() { GroupId = id, GroupName = name, Members = members, Kind = "Security", Note = note, ReadUtc = read, LoadedUtc = loaded };

    static SeatGroupRow Group(string name, string purpose = "REPORTING", Guid? entraId = null) =>
        new() { DisplayName = name, Purpose = purpose, Source = "CLOUD", EntraGroupId = entraId };

    [Fact]
    public void A_reporting_group_is_matched_to_the_job_servers_read_by_object_id_else_by_name()
    {
        var reads = new[] { Read(Engineering, "Contoso Engineering", 6, Night, Night), Read(Guid.NewGuid(), "Contoso Finance", 40, Night, Night) };

        /* By name, as the job server finds it, case aside, and spaces typed around it left out. */
        Assert.Equal(6, MicrosoftGroupReads.For(Group("contoso engineering "), reads)!.Members);
        /* By object ID where the page records one, whatever the name typed. */
        Assert.Equal(6, MicrosoftGroupReads.For(Group("Engineering (old name)", entraId: Engineering), reads)!.Members);
        /* An object ID the job server has not read: not matched by name instead. */
        Assert.Null(MicrosoftGroupReads.For(Group("Contoso Engineering", entraId: Guid.NewGuid()), reads));
        /* Not read yet, and any other purpose: nothing (a seat group's last read is the seat read's). */
        Assert.Null(MicrosoftGroupReads.For(Group("Contoso Marketing"), reads));
        Assert.Null(MicrosoftGroupReads.For(Group("Contoso Engineering", "LOB_TRACKING"), reads));
        Assert.Null(MicrosoftGroupReads.For(Group("Contoso Engineering"), []));
    }

    [Fact]
    public void Last_members_kept_only_when_the_last_run_kept_them()
    {
        /* A read in full writes both times at once. */
        Assert.False(Read(Engineering, "Contoso Engineering", 6, Night, Night).Kept);
        Assert.False(Read(Engineering, "Contoso Engineering", 6, Night, Night.AddSeconds(1), "more than one group is named Contoso Engineering; the first was read").Kept);
        /* The delete guard writes the note a night later and keeps the time of the last full read. */
        Assert.True(Read(Engineering, "Contoso Engineering", 6, Night, Night.AddDays(1), "members fell from 6 to 1, more than 15%").Kept);
        Assert.True(Read(Engineering, "Contoso Engineering", 0, null, Night).Kept);
    }

    [Fact]
    public void The_page_reads_them_from_the_Copilot_database_and_says_what_comes_next()
    {
        var model = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Admin", "SeatGroups.cshtml.cs");
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Workbench", "Admin", "SeatGroups.cshtml");
        var reads = Repo("dashboard", "CopilotInsights", "Workbench", "MicrosoftGroupReads.cs");

        Assert.Contains("MicrosoftReads = await MicrosoftGroupReads.AllAsync(insights);", model);
        /* Read only where the page lists such a group, and a failure leaves the list standing. */
        Assert.Contains("if (Groups.Any(x => x.Purpose == MicrosoftGroupReads.Purpose))", model);
        Assert.Contains("catch (Exception ex) { CopilotInsights.Infrastructure.Incident.Note(Log, ex, \"reading the job server's read", model);
        /* A table not installed yet reads as nothing read. */
        Assert.Contains("IF OBJECT_ID(N'audit.MicrosoftGroup', N'U') IS NOT NULL", reads);

        Assert.Contains("MicrosoftGroupReads.For(g, Model.MicrosoftReads)", page);
        Assert.Contains("The job server reads it in its nightly run.", page);
        Assert.Contains("Read by the job server", page);

        /* Adding one says who reads it, not the license read, which never does. */
        Assert.Contains("purpose == MicrosoftGroupReads.Purpose ? \"Group added. The job server reads its members from Entra in tonight's run; Ad hoc reporting lists it after that.\"", model);
    }
}
