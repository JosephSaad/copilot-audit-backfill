namespace CopilotInsights.Pages;

/// <summary>
/// Where a reader of each report most often goes next: two to four other reports, the most useful first, drawn
/// under the report as "See also". A link shows only where the viewer may open it. A test checks every report in
/// the navigation has at least two, that each exists in the navigation, and that none names itself.
/// </summary>
public static class RelatedReports
{
    public static IReadOnlyList<string> For(string? path) =>
        path is not null && All.TryGetValue(path.TrimEnd('/') is { Length: > 0 } p ? p : "/", out var r) ? r : [];

    public static readonly IReadOnlyDictionary<string, string[]> All = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        // Leadership
        ["/leadership"] = ["/leadership/org", "/leadership/act", "/adoption"],
        ["/leadership/act"] = ["/forecasting/optimize", "/licensing/unused", "/security", "/agents/owners"],
        ["/leadership/org"] = ["/adoption/departments", "/leadership/compare", "/workforce/managers"],
        ["/leadership/compare"] = ["/workforce/managers", "/adhoc/user-usage", "/leadership/org"],
        ["/leadership/mix"] = ["/apps", "/agents", "/leadership/usecases"],
        ["/leadership/value"] = ["/admin/assumptions", "/leadership/assumptions", "/leadership/costs", "/leadership/wins"],
        ["/leadership/wins"] = ["/leadership/value", "/leadership/usecases", "/agents/tracker"],
        ["/leadership/brief"] = ["/leadership/act", "/leadership/costs", "/leadership/ai-spend", "/security"],
        ["/leadership/ai-spend"] = ["/platforms/foundry", "/forecasting/spend-limits", "/governance/ai-apps", "/platforms/github"],
        ["/leadership/costs"] = ["/forecasting/optimize", "/leadership/assumptions", "/leadership/ai-spend", "/leadership/value"],
        ["/leadership/model-tokens"] = ["/governance/ai-apps", "/platforms/foundry/deployments", "/forecasting/spend-limits"],
        ["/leadership/credit-chargeback"] = ["/licensing/credit-use", "/agents/credits", "/forecasting/credit-commitment"],
        ["/leadership/reservations"] = ["/licensing/pool", "/licensing/chargeback", "/licensing/unused"],
        ["/leadership/usecases"] = ["/enablement/training", "/leadership/mix", "/enablement"],
        ["/leadership/boardpack"] = ["/leadership", "/leadership/value", "/adoption/targets"],
        ["/leadership/assumptions"] = ["/admin/assumptions", "/leadership/costs", "/leadership/value", "/forecasting/budget"],
        ["/group"] = ["/leadership", "/leadership/org", "/leadership/boardpack"],

        // Adoption
        ["/adoption"] = ["/adoption/not-started", "/adoption/retention", "/adoption/onboarding", "/enablement"],
        ["/adoption/by-license"] = ["/licensing/ranking", "/adoption/not-started", "/apps"],
        ["/adoption/retention"] = ["/adoption/cohorts", "/licensing/fading", "/enablement/depth"],
        ["/adoption/cohorts"] = ["/adoption/retention", "/adoption/onboarding", "/forecasting/waves"],
        ["/adoption/departments"] = ["/enablement/champions", "/leadership/org", "/workforce/families"],
        ["/adoption/targets"] = ["/adoption", "/forecasting", "/adoption/departments"],
        ["/adoption/onboarding"] = ["/adoption/not-started", "/adoption/cohorts", "/enablement/training"],
        ["/adoption/anomalies"] = ["/adoption", "/licensing/changes", "/security"],
        ["/adoption/not-started"] = ["/licensing/unused", "/licensing/swap", "/enablement/people"],

        // Licensing
        ["/licensing"] = ["/licensing/unused", "/licensing/demand", "/licensing/pool", "/forecasting"],
        ["/licensing/unused"] = ["/licensing/swap", "/forecasting/actions", "/adoption/not-started"],
        ["/licensing/ranking"] = ["/licensing/swap", "/licensing/demand", "/adoption/by-license"],
        ["/licensing/payg"] = ["/licensing/credit-use", "/licensing/license-for-credits", "/forecasting/actions"],
        ["/licensing/swap"] = ["/licensing/unused", "/licensing/demand", "/forecasting/outcomes"],
        ["/licensing/license-for-credits"] = ["/licensing/credit-use", "/licensing/payg", "/agents/credits"],
        ["/licensing/fading"] = ["/adoption/retention", "/enablement/people", "/licensing/unused"],
        ["/licensing/agent-365"] = ["/agents/inventory", "/agents/owners", "/agents"],
        ["/licensing/demand"] = ["/forecasting/waves", "/licensing/swap", "/licensing/pool"],
        ["/licensing/changes"] = ["/forecasting/outcomes", "/licensing/directory-changes", "/licensing"],
        ["/licensing/pool"] = ["/forecasting/budget", "/licensing", "/leadership/reservations"],
        ["/licensing/chargeback"] = ["/leadership/costs", "/leadership/reservations", "/leadership/credit-chargeback"],
        ["/licensing/leavers"] = ["/licensing/departures", "/licensing/directory-changes", "/agents/owners"],
        ["/licensing/non-person"] = ["/licensing/leavers", "/licensing/changes", "/security/agents"],
        ["/licensing/overlap"] = ["/licensing/suites", "/forecasting/optimize", "/leadership/costs"],
        ["/licensing/credit-use"] = ["/licensing/license-for-credits", "/agents/credits", "/forecasting/spend-limits", "/leadership/credit-chargeback"],
        ["/licensing/suites"] = ["/licensing/overlap", "/forecasting/budget", "/leadership/costs"],
        ["/licensing/reservation-holders"] = ["/leadership/reservations", "/licensing/unused", "/licensing/chargeback"],
        ["/licensing/departures"] = ["/licensing/leavers", "/licensing/directory-changes", "/licensing/swap"],
        ["/licensing/directory-changes"] = ["/licensing/leavers", "/licensing/departures", "/licensing/changes"],

        // Security
        ["/security"] = ["/security/flags", "/security/content", "/governance"],
        ["/security/content"] = ["/compliance", "/compliance/sites", "/security/flags"],
        ["/security/agents"] = ["/agents/checks", "/agents/owners", "/governance/agent-policies"],
        ["/security/guests"] = ["/security/flags", "/security/agents", "/compliance/access"],
        ["/security/flags"] = ["/security", "/security/content", "/compliance/access"],

        // Compliance
        ["/compliance"] = ["/compliance/sites", "/compliance/access", "/security/content"],
        ["/compliance/units"] = ["/compliance/access", "/compliance/sites", "/leadership/org"],
        ["/compliance/sites"] = ["/compliance", "/security/content", "/compliance/access"],
        ["/compliance/access"] = ["/compliance/units", "/security/flags", "/compliance"],
        ["/compliance/person"] = ["/compliance/access", "/security/flags", "/adhoc/user-usage"],

        // Agents
        ["/agents/mine"] = ["/agents", "/agents/checks", "/agents/credits"],
        ["/agents"] = ["/agents/inventory", "/agents/sharing", "/leadership/mix"],
        ["/agents/inventory"] = ["/agents/owners", "/agents/checks", "/governance/agent-policies", "/agents/registry"],
        ["/agents/owners"] = ["/agents/inventory", "/licensing/leavers", "/governance/agent-policies"],
        ["/agents/sharing"] = ["/agents", "/agents/inventory", "/agents/registry"],
        ["/agents/checks"] = ["/governance/agent-policies", "/security/agents", "/agents/inventory"],
        ["/agents/children"] = ["/agents/handoffs", "/agents/owners", "/agents/credits"],
        ["/agents/build"] = ["/agents/mine", "/agents/inventory", "/agents/registry"],
        ["/agents/detail"] = ["/agents", "/agents/sharing", "/agents/credits"],
        ["/agents/handoffs"] = ["/agents/children", "/agents/owners", "/agents/checks"],
        ["/agents/credits"] = ["/licensing/license-for-credits", "/licensing/credit-use", "/leadership/credit-chargeback", "/agents/inventory"],
        ["/agents/registry"] = ["/agents/tracker", "/agents/owners", "/agents/inventory"],
        ["/agents/tracker"] = ["/agents/registry", "/agents/coe"],
        ["/agents/coe"] = ["/agents/registry", "/agents/tracker", "/agents/build"],

        // Enablement
        ["/enablement"] = ["/enablement/depth", "/enablement/people", "/adoption/departments"],
        ["/enablement/depth"] = ["/enablement/training", "/apps", "/leadership/usecases"],
        ["/enablement/training"] = ["/enablement/depth", "/adoption/retention", "/leadership/usecases"],
        ["/enablement/champions"] = ["/enablement/people", "/adoption/departments", "/workforce/managers"],
        ["/enablement/people"] = ["/enablement/champions", "/adoption/not-started", "/licensing/fading"],

        // Forecasting
        ["/forecasting"] = ["/forecasting/budget", "/licensing/demand", "/adoption/targets"],
        ["/forecasting/optimize"] = ["/forecasting/actions", "/licensing/unused", "/licensing/suites", "/leadership/costs"],
        ["/forecasting/spend-limits"] = ["/leadership/ai-spend", "/licensing/credit-use", "/platforms/github", "/leadership/model-tokens"],
        ["/forecasting/credit-commitment"] = ["/leadership/credit-chargeback", "/agents/credits", "/forecasting/spend-limits"],
        ["/forecasting/budget"] = ["/forecasting/optimize", "/licensing/pool", "/leadership/costs"],
        ["/forecasting/actions"] = ["/forecasting/outcomes", "/forecasting/optimize", "/licensing/swap"],
        ["/forecasting/waves"] = ["/licensing/demand", "/forecasting/outcomes", "/adoption/onboarding"],
        ["/forecasting/outcomes"] = ["/licensing/changes", "/forecasting/actions", "/adoption/not-started"],

        // Regions
        ["/regions"] = ["/regions/patterns", "/adoption/departments", "/enablement"],
        ["/regions/patterns"] = ["/regions", "/adoption/anomalies", "/workforce"],

        // People
        ["/workforce"] = ["/workforce/families", "/workforce/managers", "/adoption/departments"],
        ["/workforce/managers"] = ["/leadership/compare", "/leadership/my-people", "/enablement/champions"],
        ["/workforce/families"] = ["/workforce", "/adoption/departments", "/leadership/usecases"],

        // App owners
        ["/apps"] = ["/leadership/mix", "/enablement/depth", "/adoption/by-license"],
        ["/apps/detail"] = ["/apps", "/leadership/usecases", "/enablement/depth"],

        // Governance
        ["/governance"] = ["/security", "/governance/ai-apps", "/compliance"],
        ["/platforms/foundry"] = ["/platforms/foundry/deployments", "/platforms/foundry/posture", "/leadership/ai-spend"],
        ["/platforms/foundry/deployments"] = ["/platforms/foundry", "/governance/ai-apps", "/leadership/model-tokens"],
        ["/platforms/foundry/posture"] = ["/platforms/foundry/deployments", "/governance/ai-apps", "/platforms/github/posture"],
        ["/platforms/github"] = ["/platforms/github/seats", "/leadership/ai-spend", "/platforms/github/posture"],
        ["/platforms/github/seats"] = ["/platforms/github", "/licensing/leavers", "/licensing/directory-changes"],
        ["/leadership/my-people"] = ["/leadership/my-agents", "/leadership/org", "/licensing/demand"],
        ["/leadership/my-agents"] = ["/leadership/my-people", "/agents", "/agents/inventory"],
        ["/leadership/person"] = ["/leadership/my-people", "/leadership/my-agents", "/leadership/usecases"],
        ["/adhoc/agent-usage"] = ["/adhoc/user-usage", "/agents/inventory", "/agents/sharing"],
        ["/adhoc/user-usage"] = ["/adhoc/agent-usage", "/leadership/compare", "/licensing/unused"],
        [Nav.WeeklyReport] = ["/adoption", "/security", "/leadership"],
        ["/platforms/github/posture"] = ["/platforms/github", "/platforms/foundry/posture", "/platforms/github/seats"],
        ["/governance/ai-apps/resource"] = ["/governance/ai-apps", "/platforms/foundry/deployments", "/platforms/foundry/posture"],
        ["/governance/agent-policies"] = ["/agents/checks", "/agents/owners", "/security/agents"],
        ["/governance/ai-apps"] = ["/platforms/foundry/posture", "/leadership/ai-spend", "/platforms/foundry/deployments"],
    };
}
