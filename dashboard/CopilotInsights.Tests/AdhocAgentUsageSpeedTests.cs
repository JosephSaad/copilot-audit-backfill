using CopilotInsights.Pages.Adhoc;
using Xunit;

namespace CopilotInsights.Tests;

/// <summary>
/// Ad hoc reporting's Agent usage reads the agent workbook's sheet once for all its agents. It read the sheet again
/// for each agent, which took minutes on a workbook of some thousands of agents and the page gave up. The figures and
/// who may open the page are as they were.
/// </summary>
public class AdhocAgentUsageSpeedTests
{
    static string Repo(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine([d.FullName, .. path]))) return File.ReadAllText(Path.Combine([d.FullName, .. path]));
        throw new FileNotFoundException(string.Join('/', path));
    }

    static int Count(string text, string part) => (text.Length - text.Replace(part, "").Length) / part.Length;

    [Fact]
    public void The_sheet_is_read_once_for_every_agent_not_once_for_each()
    {
        var sql = AgentUsageModel.WorkbookSql(inventory: true, creatorCol: "CreatedByUPN");
        Assert.Equal(1, Count(sql, "FROM dbo.AgentInventory AS s"));
        Assert.DoesNotContain("APPLY", sql);
        Assert.DoesNotContain("TOP (1)", sql);
        // One row for an id, the sheet's id trimmed as the workbook load trims it, then joined by an index.
        Assert.Contains("PARTITION BY LEFT(LTRIM(RTRIM(CAST(s.AgentId AS NVARCHAR(4000)))), 100)", sql);
        Assert.Contains("WHERE x.rn = 1 AND x.Id IS NOT NULL", sql);
        Assert.Contains("CREATE UNIQUE CLUSTERED INDEX IX_cr ON #cr (Id);", sql);
        Assert.Contains("LEFT JOIN #cr AS c ON c.Id = i.InventoryAgentId", sql);
        // The creator as before: trimmed, blank is none, 256 characters.
        Assert.Contains("LEFT(NULLIF(LTRIM(RTRIM(CAST(s.[CreatedByUPN] AS NVARCHAR(4000)))), N''), 256) AS Creator", sql);
        // The sheet is read before #wb is filled from it.
        Assert.True(sql.IndexOf("INTO #cr", StringComparison.Ordinal) < sql.IndexOf("INTO #wb", StringComparison.Ordinal));
    }

    [Fact]
    public void An_id_the_sheet_holds_twice_gives_the_same_creator_every_time()
    {
        var sql = AgentUsageModel.WorkbookSql(true, "CreatedBy");
        const string creator = "LEFT(NULLIF(LTRIM(RTRIM(CAST(s.[CreatedBy] AS NVARCHAR(4000)))), N''), 256)";
        // The row that names a creator first, and of those the first by name: not whichever row the server meets.
        Assert.Contains($"ORDER BY CASE WHEN {creator} IS NULL THEN 1 ELSE 0 END, {creator}) AS rn", sql);
    }

    [Fact]
    public void The_workbook_table_has_the_same_columns_and_an_index_for_each_way_it_is_searched()
    {
        foreach (var sql in new[] { AgentUsageModel.WorkbookSql(true, "CreatedByUPN"), AgentUsageModel.WorkbookSql(true, null) })
        {
            Assert.Contains("SELECT i.InventoryAgentId, i.AgentKey, ", sql);
            Assert.Contains("NULLIF(LTRIM(RTRIM(COALESCE(i.OwnerUpn, al.Owner))), N'') AS Owner", sql);
            Assert.Contains("LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = i.AgentKey", sql);
            Assert.Contains("CREATE CLUSTERED INDEX IX_wb ON #wb (InventoryAgentId);", sql);
            Assert.Contains("CREATE INDEX IX_wb_Owner ON #wb (Owner);", sql);
            Assert.Contains("CREATE INDEX IX_wb_Creator ON #wb (Creator);", sql);
            Assert.Contains("CREATE INDEX IX_wb_Key ON #wb (AgentKey) INCLUDE (InventoryAgentId);", sql);
        }
    }

    [Fact]
    public void A_sheet_that_names_no_creator_is_not_read_and_no_workbook_gives_an_empty_table()
    {
        var none = AgentUsageModel.WorkbookSql(true, null);
        Assert.DoesNotContain("dbo.AgentInventory", none);
        Assert.DoesNotContain("#cr", none);
        Assert.Contains("CAST(NULL AS NVARCHAR(256)) AS Creator", none);

        var empty = AgentUsageModel.WorkbookSql(false, null);
        Assert.StartsWith("CREATE TABLE #wb (InventoryAgentId NVARCHAR(100) COLLATE DATABASE_DEFAULT PRIMARY KEY, AgentKey INT NULL, Creator NVARCHAR(256)", empty);
        Assert.DoesNotContain("dash.AgentInventory", empty);
        Assert.DoesNotContain("dbo.AgentInventory", empty);
    }

    [Fact]
    public void An_agent_used_and_not_owned_finds_its_workbook_id_in_one_pass()
    {
        var sql = AgentUsageModel.UsedOnlySql;
        Assert.DoesNotContain("TOP (1)", sql);
        // The first id for the key, as before, and only for agents the scope does not own.
        Assert.Contains("SELECT w.AgentKey, MIN(w.InventoryAgentId) AS InventoryAgentId FROM #wb AS w WHERE w.AgentKey IS NOT NULL GROUP BY w.AgentKey", sql);
        Assert.Contains("WHERE NOT EXISTS (SELECT 1 FROM #own AS o WHERE o.AgentKey = u.AgentKey)", sql);
        Assert.StartsWith("INSERT INTO #a (InventoryAgentId, AgentKey, Owned)", sql);
    }

    [Fact]
    public void The_page_runs_those_statements_and_everything_after_them_is_as_it_was()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Adhoc", "AgentUsage.cs");
        Assert.Contains("var wb = WorkbookSql(inventory, creatorCol);", page);
        Assert.Contains("{(OwnedOnly ? \"\" : UsedOnlySql)}", page);
        Assert.Equal(1, Count(page, "dbo.AgentInventory AS s"));
        // The tiles count every agent of the scope whatever the list is narrowed to, so use is still worked out for all of them.
        Assert.Contains("FROM dash.UserItemDay AS ui JOIN #people AS p ON p.UserKey = ui.UserKey", page);
        Assert.Contains("SELECT COUNT(*) AS Agents, COUNT(CASE WHEN Owned = 1 THEN 1 END) AS Owned, COUNT(CASE WHEN N > 0 THEN 1 END) AS Used,", page);
        Assert.Contains("AND (@rel = 'either' OR (@rel = 'owned' AND Owned = 1) OR (@rel = 'used' AND N > 0) OR (@rel = 'both' AND Owned = 1 AND N > 0) OR (@rel = 'idle' AND Owned = 1 AND N = 0))", page);
    }

    [Fact]
    public void Who_may_open_the_page_is_as_it_was()
    {
        var page = Repo("dashboard", "CopilotInsights", "Pages", "Adhoc", "AgentUsage.cs");
        Assert.Contains("public class AgentUsageModel(PageServices s) : AdhocPage(s)", page);
        Assert.DoesNotContain("RequiredRole", page);
        var adhoc = Repo("dashboard", "CopilotInsights", "Pages", "Adhoc", "Adhoc.cs");
        Assert.Contains("public override string? RequiredRole => Roles.AdhocReporting;", adhoc);
    }
}
