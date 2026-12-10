using Governance.Application.Queries;

namespace Governance.Web.Infrastructure;

/// <summary>
/// The job server's last read of the Microsoft groups for reporting (audit.MicrosoftGroup, written each night by
/// tools\Import-MicrosoftGroups.ps1), for the Seat groups page: those groups are not seat groups, so the seat read
/// that fills the page's "Last read" for the others never reads them.
/// </summary>
public static class MicrosoftGroupReads
{
    public sealed class Read
    {
        public Guid GroupId { get; set; }
        public string GroupName { get; set; } = "";
        public int Members { get; set; }
        public string? Kind { get; set; }
        public string? Note { get; set; }
        public DateTime? ReadUtc { get; set; }
        public DateTime LoadedUtc { get; set; }

        /// <summary>
        /// The last run kept the members before it (the delete guard): it wrote the group's note without its members,
        /// so the time it looked is later than the time it last read them.
        /// </summary>
        public bool Kept => ReadUtc is null || LoadedUtc - ReadUtc.Value > TimeSpan.FromMinutes(1);
    }

    public const string Purpose = "REPORTING";

    /// <summary>Every group the job server has read; none before its first run, or before the table is installed.</summary>
    public static async Task<IReadOnlyList<Read>> AllAsync(CopilotInsights.Infrastructure.Db insights) =>
        await insights.QueryAsync<Read>(
            """
            IF OBJECT_ID(N'audit.MicrosoftGroup', N'U') IS NOT NULL
                EXEC (N'SELECT GroupId, GroupName, Members, Kind, Note, ReadUtc, LoadedUtc FROM audit.MicrosoftGroup;');
            """);

    /// <summary>
    /// A Microsoft group for reporting's last read: by its Entra object ID where the page records one, else by its name
    /// (as the job server finds it, case aside); null for any other purpose, or before the job server has read it.
    /// </summary>
    public static Read? For(SeatGroupRow group, IReadOnlyList<Read> reads)
    {
        if (group.Purpose != Purpose) return null;
        return group.EntraGroupId is Guid id
            ? reads.FirstOrDefault(r => r.GroupId == id)
            : reads.FirstOrDefault(r => string.Equals(r.GroupName, group.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
