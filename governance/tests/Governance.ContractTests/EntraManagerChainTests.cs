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
            {"id":"1","displayName":"Houchin, Amanda R","userPrincipalName":"amanda.houchin@contoso.com","employeeHireDate":"2014-03-10T00:00:00Z",
             "manager":{"id":"2","displayName":"Stout, Jared C","userPrincipalName":"jared.stout@contoso.com",
               "manager":{"id":"3","displayName":"Overstrom, Alexander E","userPrincipalName":"alex.overstrom@contoso.com",
                 "manager":{"id":"4","displayName":"Demchak, Bill","userPrincipalName":"bill.demchak@contoso.com"}}}}
            """;
        using var doc = JsonDocument.Parse(json);
        var p = GraphClient.ParsePersonWithManagers(doc.RootElement, "amanda.houchin@contoso.com");
        Assert.Equal("Houchin, Amanda R", p.DisplayName);
        Assert.Equal(new DateTime(2014, 3, 10), p.HireDate?.Date);
        Assert.Equal(["jared.stout@contoso.com", "alex.overstrom@contoso.com", "bill.demchak@contoso.com"], p.Managers.Select(m => m.UserPrincipalName));
    }

    [Fact]
    public void A_user_with_no_manager_has_an_empty_chain()
    {
        using var doc = JsonDocument.Parse("""{"id":"1","displayName":"Top","userPrincipalName":"top@contoso.com"}""");
        Assert.Empty(GraphClient.ParsePersonWithManagers(doc.RootElement, "top@contoso.com").Managers);
    }
}
