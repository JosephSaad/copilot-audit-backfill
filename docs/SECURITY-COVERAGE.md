# Purview AI security signals: what the dashboard covers

Microsoft Purview reports more about AI use than Copilot's audit records carry. This page lists each Purview AI
security signal, where the dashboard shows it, and what each signal it does not show would take. *Security signals*
(`/security`) has the same list in its last panel, **Which Purview signals this page covers**. Written for 3.9.8.

## Covered on Security signals

These come from Copilot's own audit records (`CopilotInteraction`), which every install loads.

| Signal | Where | Notes |
|---|---|---|
| Jailbreak attempts | *Security signals*; *Flagged interactions* | `JailbreakDetected` on the record. |
| Prompt injections in content Copilot read | *Security signals*; *Flagged interactions* | `XPIADetected` on a resource the interaction read. |
| Resources a policy blocked | *Security signals*; *Flagged interactions* | A resource whose `PolicyDetails` carry an outcome other than None. A resource that only failed to load is not counted. |
| The policy and rule behind each block (3.9.8) | *Security signals* › *Blocked resources by policy*; *Flagged interactions* › *Blocked by policy* | Read from each blocked resource's `PolicyDetails`: the policy's name, or its id, or its type where the record names neither (*Purview policy (not named)*), with the first rule's name where the record carries one. Only policies whose outcome is other than None. A record purged from the audit tables keeps its block in the totals; its policy shows as *Policy not recorded*. |
| Most sensitive label on a flagged interaction (3.9.8) | *Flagged interactions* › *Most sensitive label*, with a filter | Of the labels on content the interaction read, the one ranked most sensitive on Admin › Reference data. Ranked when the page is read, so a change of ranks shows at once. *No labeled content* filters those without one. |
| Web search (3.9.8) | *Security signals* › *Web searches* figure and *Web searches over time*; *Apps* | Interactions grounded in a public web search (Bing). Shown as use beside the signals: not added to any signal total, rate or unit figure. |

Every figure on *Security signals* that links opens *Flagged interactions* with the same count: the jailbreak and
injection figures by kind, and each bar of *Blocked resources by policy* by kind and policy (all triage states). The
web search figure does not link: there is no list of web searches. *Flagged interactions* is for the Security role
only; *Security signals* names no one.

## Covered on Compliance

| Signal | Where | Notes |
|---|---|---|
| Sensitivity labels on content Copilot read | Compliance › *Sensitive content*, *Access to labeled content* | By label, site and person. |
| Sites a policy blocked Copilot from | Compliance › *Sensitive content* | Counts; personal OneDrive sites are grouped without the Compliance role or in privacy mode. |

## Covered with a setting

| Signal | Where | What it takes |
|---|---|---|
| Data loss prevention rule matches, by policy and workload | Compliance › *Sensitive content* | The activity database set up, and `ComplianceDLPSharePoint`, `ComplianceDLPExchange` and `DLPEndpoint` named in `ActivityRecordTypes` in `copilot-audit.settings.psd1`. These are every DLP match in the tenant, not only Copilot's. |
| Connected AI apps (`ConnectedAIAppInteraction`) | Governance › *AI apps beyond Copilot* | The activity database set up. |
| Teams meeting AI notes | *Apps* | The activity database set up. |
| Administrators' actions on agents | Agents › *Build and publish*; Governance › *Agent policies* | Loaded with the agent records. |

## Not covered, and what each would take

| Signal | What it takes |
|---|---|
| Non-Microsoft AI apps (AIAppInteraction) | Pay-as-you-go billing for Purview audit turned on in the tenant (charged per record), and record type `AIAppInteraction` (284 in the Management Activity API schema) added to the load. Not done: it brings a cost the tenant has to choose. |
| Admin changes to Copilot settings, plugins and promptbooks | The record types added to the load: `UpdateCopilotSettings` (325), `CreateCopilotPlugin` to `DisableCopilotPlugin` (310 to 314), `CreateCopilotPromptBook` to `DisableCopilotPromptBook` (320 to 324), and a page for them. Graph's audit log query reads them with the permission the load already has. |
| Sensitive info types in prompts and responses | Data Security Posture Management (DSPM) for AI. For Microsoft 365 Copilot, auditing is enough for Activity explorer to show *AI interaction* and *Sensitive info types* events; other AI apps need a DSPM for AI collection policy. Microsoft Graph has no Activity explorer API. The only export is the Security & Compliance PowerShell cmdlet `Export-ActivityExplorerData`, so a new loader on a new data source, run under an account with Activity explorer permissions. |
| Risky AI usage (Insider Risk Management) | The Risky AI usage policy enabled, Insider Risk Management's alerts shared with Microsoft Defender XDR, and a new loader reading them through Graph security alerts (`alerts_v2`) with `SecurityAlert.Read.All`, a permission beyond the `AuditLogsQuery.Read.All`, `User.Read.All` and `LicenseAssignment.Read.All` the load has. Microsoft's Defender integration page should be checked for which Insider Risk events it carries before building this. |
| Unethical or inappropriate AI interactions (Communication Compliance) | A Communication Compliance policy for Copilot interactions enabled. No Graph or PowerShell API exports its matches: the portal's report export, or a new loader for its audit records (`SupervisionRuleMatch`, record type `ComplianceSupervisionExchange`), which carry the match, not the reviewer's classification. |

## Sources

Microsoft Learn, as of December 2026:

- Copilot audit records and PolicyDetails: https://learn.microsoft.com/purview/audit-copilot
- Record types (AIAppInteraction, the Copilot plugin, promptbook and settings types): https://learn.microsoft.com/office/office-365-management-api/office-365-management-activity-api-schema
- Other AI apps and pay-as-you-go billing: https://learn.microsoft.com/purview/ai-other-apps
- DSPM for AI and Activity explorer: https://learn.microsoft.com/purview/dspm-for-ai-considerations
- Export-ActivityExplorerData: https://learn.microsoft.com/powershell/module/exchangepowershell/export-activityexplorerdata
- Graph security alerts: https://learn.microsoft.com/graph/api/security-list-alerts_v2
- Insider Risk Management alerts in Defender XDR: https://learn.microsoft.com/defender-xdr/irm-investigate-alerts-defender
- Communication Compliance reports: https://learn.microsoft.com/purview/communication-compliance-reports-audits
