using System.Text.Json;
using Governance.Infrastructure;

namespace Governance.ContractTests;

/// <summary>A user read with $expand=manager($levels=max): each manager holds the next one up.</summary>
public class EntraManagerChainTests
{
    [Fact]
    public void Every_manager_up_to_the_top_is_read_nearest_first()
    {
        const string json = """
            {"id":"1","displayName":"Doe, Jane A","userPrincipalName":"jane.doe@contoso.com","employeeHireDate":"2015-04-01T00:00:00Z",
             "manager":{"id":"2","displayName":"Roe, Sam B","userPrincipalName":"sam.roe@contoso.com",
               "manager":{"id":"3","displayName":"Lee, Pat C","userPrincipalName":"pat.lee@contoso.com",
                 "manager":{"id":"4","displayName":"Ray, Kim","userPrincipalName":"kim.ray@contoso.com"}}}}
            """;
        using var doc = JsonDocument.Parse(json);
        var p = GraphClient.ParsePersonWithManagers(doc.RootElement, "jane.doe@contoso.com");
        Assert.Equal("Doe, Jane A", p.DisplayName);
        Assert.Equal(new DateTime(2015, 4, 1), p.HireDate?.Date);
        Assert.Equal(["sam.roe@contoso.com", "pat.lee@contoso.com", "kim.ray@contoso.com"], p.Managers.Select(m => m.UserPrincipalName));
    }

    [Fact]
    public void A_user_with_no_manager_has_an_empty_chain()
    {
        using var doc = JsonDocument.Parse("""{"id":"1","displayName":"Top","userPrincipalName":"top@contoso.com"}""");
        Assert.Empty(GraphClient.ParsePersonWithManagers(doc.RootElement, "top@contoso.com").Managers);
    }
}
