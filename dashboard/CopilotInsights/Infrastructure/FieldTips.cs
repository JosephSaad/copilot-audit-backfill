using System.Text.RegularExpressions;

namespace CopilotInsights.Infrastructure;

/// <summary>
/// The information icon's text for each field of the forms the pages write: a setting's own description, as
/// dash.Setting keeps it, and for the other fields the text here, by the field's name on its page, or by its name alone.
/// Every field had none: its help sat in paragraphs under the button, or nowhere.
/// </summary>
public static partial class FieldTips
{
    /// <summary>By "page|field" first, then by field: what a field takes, its unit, and what it changes.</summary>
    public static readonly IReadOnlyDictionary<string, string> Fixed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        /* Admin › Directory quality: a setting saved before the next install has no description in dash.Setting yet. */
        ["/admin/directory|OtherDirectoryDomains"] = "More AD domains the nightly load reads, comma-separated (prod.contoso.com): for people whose account there signs in on premises with an ID of its own and to Microsoft 365 with its mail. They are keyed by mail; an account linked to the same person in the users' domain is left to that account. Empty: OtherDomains in the settings file.",
        /* Admin › Targets and assumptions: the price list and the suites. */
        ["/admin/assumptions|price"] = "What one unit costs a month (a credit: each), in the currency set under General on this page, after any discount your agreement gives.",
        ["tierFrom"] = "From this many licenses every license costs the volume price. Empty: no volume price.",
        ["tierPrice"] = "What each license costs a month once the licenses reach the number beside it.",
        ["dbGb"] = "Dataverse database capacity each license adds to the tenant, in GB (Power Apps Premium: 0.25).",
        ["fileGb"] = "Dataverse file capacity each license adds to the tenant, in GB (Power Apps Premium: 2).",
        ["spare"] = "The share of this product's licenses kept unassigned on purpose, in percent. Empty: the default share above.",
        ["capacity"] = "Yes: bought for the Dataverse capacity or the volume price it brings, so its unassigned and unused licenses are never counted as a possible saving.",
        ["includes"] = "What the suite already includes, so it is not counted twice: COPILOT, POWER_BI_PRO, separated by commas.",
        ["enabled"] = "Off leaves the suite out of Suite fit and Costs and savings.",
        ["minutes"] = "The minutes one interaction in this app saves. Empty: the default minutes.",
        ["/admin/assumptions|metric"] = "Adoption: license holders who used Copilot over all holders. Share of people active: everyone who used it over everyone. People active: a number of people.",
        ["/admin/assumptions|root"] = "A manager's sign-in (UPN): the target is for their part of the organization. Empty: the whole organization.",
        ["/admin/assumptions|value"] = "The target: a percentage up to 100, or a number of people for People active.",
        ["/admin/assumptions|start"] = "The day progress is measured from.",
        ["/admin/assumptions|due"] = "The day the target is due.",
        /* Leadership › Copilot reservations. */
        ["/leadership/reservations|orgId"] = "The organization's persistent chargeback ID: kept for good, so a reorganization does not move its billing.",
        ["/leadership/reservations|leader"] = "The leader's sign-in (UPN): everyone under them in the org chart counts with the organization. Empty: a pool with no one under it.",
        ["/leadership/reservations|costCenter"] = "The cost center the organization is billed to (optional).",
        ["/leadership/reservations|reserved"] = "Copilot licenses reserved for the organization: a whole number.",
        ["/leadership/reservations|from"] = "The first day this applies. A new row ends the organization's open row the day before.",
        ["/leadership/reservations|to"] = "The last day this applies. Empty: until changed.",
        ["/leadership/reservations|end"] = "The last day this reservation is in effect: past months keep it, and the organization has none after it until a new row starts.",
        ["rate"] = "What one license costs a month after any discount, the rate the organizations are billed at.",
        ["baseline"] = "The unassigned add-on licenses counted when the purchase gate started (1,136 in the policy's example). Empty: no gate.",
        ["percent"] = "The share of the baseline's unassigned licenses to assign before more are bought, in percent (95 in the policy).",
        ["/leadership/reservations|upn"] = "The account's sign-in (UPN).",
        ["/leadership/reservations|category"] = "Why the Technology pool funds it: an executive, service, test, shared, migration or exception account.",
        ["/leadership/reservations|owner"] = "The person accountable for it.",
        ["/leadership/reservations|approval"] = "The approval's reference (a ticket or a change number).",
        ["/leadership/reservations|review"] = "The day the allocation is reviewed: it is an exception after it.",
        /* Governance › AI apps beyond Copilot: the resource map. */
        ["lob"] = "The owning team: the team the resource belongs to.",
        ["env"] = "Production, development or test: guessed from the name (prod, dev, uat) until set here.",
        ["notes"] = "Anything worth knowing about the resource.",
        ["note"] = "A note, kept with the row.",
        /* Admin › Access. */
        ["PaygInteractionCost"] = "What one metered agent or work-grounded chat interaction costs without a license, in the currency above: 0.12 is 12 Copilot Credits at 0.01 each.",
        ["TimeZone"] = "The zone every time on the dashboard is shown in, and digests, alerts and extracts go out by. Default: the zone the data's days are cut in.",
        ["HeaderLinkLabel"] = "The words of the link in the header of every page, up to 60 characters (Copilot hub). Empty, with the address empty too: no link.",
        ["HeaderLinkUrl"] = "Where the link goes: a web address that starts with https:// or http://, up to 400 characters. It opens in a new tab.",
        /* Admin › Access › Rules: the message for people without access. */
        ["NoAccessHeading"] = "The heading a person with no access sees, in your own words, up to 100 characters (Ask for access to AI Insights). Empty: the standard heading. Empty this box and the message box, then save, to go back to the standard wording.",
        ["NoAccessBody"] = "What a person with no access should do, in your own words, up to 2,000 characters: who to ask, a request form's address, an email address (https://help.contoso.com/access, avery.morgan@contoso.com). " +
                           "Plain text: each line is a paragraph, and https:// and email addresses become links; nothing else does. Empty, with the heading empty too: the standard wording.",
        ["NoAccessAdmins"] = "Ticked: the names of up to three administrators follow your message, as they follow the standard wording (none in privacy mode). Not ticked: your message alone. With the standard wording the names are always shown.",
        ["principal"] ="A person's name or sign-in (UPN), or a group as DOMAIN\\Group: the role reaches the group's members.",
        ["who"] = "A person's name or sign-in (UPN): what they may see, and why.",
        ["entraGroup"] = "An Entra ID group, by its name: the grant is kept by its object ID, and reaches its members, nested groups included, checked through Microsoft Graph at sign-in.",
        ["orgWide"] = "For the sections ticked here, and no others. Their own team: they show the person and everyone under them in the directory. Whole company: they show everyone, with the company-wide pages in them (such as license pool, budget, costs and AI spend); other sections do not change. People at levels 1 and 2 always see the whole company. Power BI does not follow this choice. To widen every section at once, and Power BI, use the role Company-wide access.",
        ["section"] = "Each box is a header in the menu. Ticked, the header and its reports appear; not ticked, the header is gone and its reports are refused, whatever the person's level.",
        ["named"] = "Adds the lists that name people (who has not started, unused licenses, flagged interactions) in the ticked sections that have them. Off: the figures only. Privacy mode still hides every name.",
        ["role"] = "Company-wide access: every section the person has, from any grant or group, shows the whole company, with the company-wide pages in them; it opens no section by itself, and Power BI's Organization role follows it. Admin: the Admin pages. Preview: every beta report and beta Copilot seat page, where the person may open it already. Stories, where success stories are offered: the success stories. Ad hoc reporting: the Ad hoc reporting section, and the whole company in every other section the person has.",
        ["seatAccess"] = "Everything that opens Copilot Seat Management (the Governance Workbench, where the whole Workbench is in use), in one place. The section puts it in a person's menu for their own line of business. " +
                         "A central role opens it for every line of business and needs no section. These decide which pages open; what a person may do on them is their seat role, kept in Admin › Access.",
        ["/admin/access|profile"] = "A profile is a named set of sections and roles, kept on the Profiles tab: whoever holds it has what it gives, and a change to it reaches everyone who holds it.",
        ["/admin/access|edit"] = "A person's name or sign-in (UPN), or an AD group as DOMAIN\\Group. Open shows everything they hold, to change in one step; someone new holds nothing yet.",
        ["/admin/access|holding"] = "Lists only the people and groups who hold this profile or role.",
        ["/admin/access|type"] = "User for one person; Group for an AD group (DOMAIN\\Group) or an Entra group, whose members get the grant.",
        ["previewPage"] = "The beta reports (Admin › Reports shown) this person or group may open, inside the sections they see already. None ticked: no preview. Granting again replaces the reports ticked.",
        ["/admin/reports|beta"] = "Beta: only administrators and the people given a preview of it (Admin › Access) see this report, with a Beta badge. Untick it to show the report to everyone with its section.",
        /* Success stories. */
        ["/subscriptions|days"] = "The period the email covers, counted back from the newest complete day at each send: the report's own period choices.",
        ["/subscriptions|frequency"] = "Daily is every weekday (Monday to Friday), for a period of up to 30 days. Weekly and monthly suit any period.",
        ["/subscriptions|dayOfWeek"] = "The day a weekly email comes. Not used for daily or monthly.",
        ["/subscriptions|dayOfMonth"] = "The day a monthly email comes, 1 to 28, so every month has it. Not used for daily or weekly.",
        ["/subscriptions|time"] = "When the email goes, in the dashboard's time zone, on the hour or half hour. If the night's refresh is late, it waits for it until the time set on Admin › Alerts and digests.",
        ["StoriesPerReport"] = "How many success stories the weekly report quotes, of those ticked on the Success stories page, oldest approved first: 0 to 10. 0 leaves them out. Default 3.",
        ["StoriesReminderTo"] = "Email addresses, separated by ;, that get one reminder the day before the weekly report when stories wait for review or none is ticked. Empty: no reminder.",
        ["/stories|quote"] = "What Copilot did for you, in your own words: what you asked, what it gave you, what it saved or made better. Up to 2,000 characters.",
        ["/stories|app"] = "Where it happened: Word, Teams, Outlook, Copilot Chat or an agent's name (optional).",
        ["/stories|useCase"] = "What kind of work it was: a summary, a first draft, an analysis, meeting notes (optional).",
        ["/stories|minutesSaved"] = "About how many minutes it saves you a week, as a whole number (optional).",
        ["/stories|mayName"] = "Ticked: the weekly report may quote you by name. Not ticked: as a colleague in your department, or a colleague, where the department is small.",
        ["/stories|reason"] = "Why the story is declined, as the person who entered it sees it.",
        ["/stories|status"] = "Which stories to list: waiting for review, approved, sent, declined, withdrawn, or all.",
        /* Admin › Access profiles. */
        ["/admin/access|name"] = "The profile's name, as people ask for it (Agent program lead).",
        ["/admin/access|description"] = "What the profile is for, and who should hold it (optional).",
        ["/admin/access|owner"] = "The person who answers for the profile: who should hold it, and what it gives (optional).",
        ["/admin/access|approver"] = "Who approves a request for it, as people asking are told: a person or a group (optional). The approval itself is set in the access package.",
        ["/admin/access|maxDays"] = "How long access lasts once granted, as the access package sets it, in days (optional). Shown beside the request link.",
        ["/admin/access|requestUrl"] = "Where people ask for the profile: its Entra access package's My Access link, https:// only (optional). Shown to anyone refused a page it opens.",
        /* Views of a leader's organization: shared by the leader on My people's usage, or by an administrator in Admin › Access. */
        ["/leadership/my-people|person"] = "One of the people who report to you, at any depth: their name or sign-in (UPN). They see your organization on My people's usage, My people's agents and Person details, as you see it there, and nothing else of yours.",
        ["/leadership/my-people|days"] = "How long the view lasts from today, at most 90 days. It stops working at its end; renew it before then to keep it.",
        ["/admin/access|leader"] = "The leader whose organization is shown: their name or sign-in (UPN). Anyone with people reporting to them in the directory.",
        ["/admin/access|person"] = "Who may see it: anyone in the directory, inside the leader's organization or not. They see it on My people's usage, My people's agents and Person details only, as the leader sees it there.",
        ["/admin/access|days"] = "How long the view lasts from today, at most 90 days. It stops working at its end; renew it before then to keep it.",
        ["/admin/access|reason"] = "Why this person needs to see the leader's organization (required, up to 400 characters). The leader sees it beside the view, and it is kept in the audit log.",
        /* Admin › Alerts and digests. */
        ["/admin/notifications|name"] = "A name for the digest, shown in its subject line.",
        ["recipients"] = "Email addresses, separated by commas or semicolons.",
        ["url"] = "The webhook's address, https:// only: a Teams or Slack incoming webhook, or your own endpoint.",
        ["/admin/notifications|root"] = "A manager's sign-in (UPN): the digest covers their part of the organization. Empty: everyone.",
        ["/admin/notifications|upn"] = "A manager's name or sign-in (UPN).",
        /* Admin › Email. */
        ["ExoClientSecret"] = "The app registration's client secret, for OAuth sign-in to Exchange Online. Kept encrypted; leave it empty to keep the one saved.",
        ["SmtpPassword"] = "The SMTP account's password. Kept encrypted; leave it empty to keep the one saved.",
        ["/admin/email|to"] = "Where the test message goes.",
        /* Forecasting › Budget and renewal: the contracts. */
        ["/forecasting/budget|name"] = "The agreement's name, as Finance knows it.",
        ["seats"] = "The Copilot licenses the agreement buys.",
        ["/forecasting/budget|price"] = "What one Copilot license costs a month under this agreement, after its discount: the price that settles disagreements with Admin › Targets and assumptions.",
        ["/forecasting/budget|start"] = "The day the agreement started.",
        ["renewal"] = "The day the agreement renews.",
        /* Leadership › Credit chargeback: the routing register and the charge rate. */
        ["/leadership/credit-chargeback|environment"] = "The Power Platform environment, named exactly as the admin center's consumption report names it: that name matches its credits.",
        ["/leadership/credit-chargeback|path"] = "LoB Productivity or LoB Business Application: charged to a credit group. Enterprise Shared: funded centrally, never charged to one. Innovation: pilots and development, charged to its sponsor if it names one.",
        ["/leadership/credit-chargeback|orgId"] = "The credit group charged: its persistent Org ID, as Copilot reservations lists it. Required for the two LoB paths; empty for Enterprise Shared.",
        ["/leadership/credit-chargeback|costCenter"] = "The cost center the environment's credits are billed to (optional).",
        ["/leadership/credit-chargeback|owner"] = "The person accountable for the environment's spend: their sign-in or name (optional).",
        ["/leadership/credit-chargeback|policy"] = "The Power Platform billing policy the environment is linked to, as a label for reconciliation (optional).",
        ["/leadership/credit-chargeback|from"] = "The first day this route applies. A new route ends the environment's open one the day before, so past months keep theirs.",
        ["/leadership/credit-chargeback|to"] = "The last day this route applies. Empty: until changed.",
        ["/leadership/credit-chargeback|end"] = "The last day this route is in effect: past months keep it, and the environment is not routed after it until a new route starts.",
        ["/leadership/credit-chargeback|rate"] = "What one Copilot Credit is charged back at, after any discount, in the license currency (0.01 at list price). Empty: the price list's pay-as-you-go credit.",
        /* Forecasting › Credit commitment. */
        ["/forecasting/credit-commitment|name"] = "A name for the commitment, as Finance knows it (Copilot Credit P3 FY27).",
        ["/forecasting/credit-commitment|amount"] = "What was committed, in its currency: the commit units bought.",
        ["/forecasting/credit-commitment|currency"] = "The commitment's currency code (USD). Empty: the license currency.",
        ["/forecasting/credit-commitment|draw"] = "What one Copilot Credit draws from the commitment: 0.01 at list price, unless the agreement sets another.",
        ["/forecasting/credit-commitment|start"] = "The first day of the commitment's term.",
        ["/forecasting/credit-commitment|end"] = "The last day of the term: what is left after it is lost.",
        ["/forecasting/credit-commitment|alertDays"] = "Warn, on this page and by email to the license alert recipients, when the commitment is projected to run out this many days before its term ends, or to leave this many days' worth unused. 0 turns it off.",
        ["/forecasting/credit-commitment|scope"] = "The Azure scope it applies to (a billing account, subscription or resource group), as a label (optional).",
        /* Leadership › My people's usage and My people's agents, and Ad hoc reporting's two lists. */
        ["/leadership/my-people|d"] = "The period the use is counted over, ending on the latest day loaded: the last 7, 14, 30, 90, 180, 365 or 730 days, or all the data. Or give dates of your own in From and To instead: the period then shows Your own dates.",
        ["/leadership/my-people|from"] = "A first day of your own, in place of the period. With To empty, from that day to the latest day loaded.",
        ["/leadership/my-people|to"] = "A last day of your own, included, in place of the period. With From empty, everything up to that day.",
        ["/leadership/my-agents|d"] = "The period the use is counted over, ending on the latest day loaded: the last 7, 14, 30, 90, 180, 365 or 730 days, or all the data. Or give dates of your own in From and To instead: the period then shows Your own dates.",
        ["/leadership/my-agents|from"] = "A first day of your own, in place of the period. With To empty, from that day to the latest day loaded.",
        ["/leadership/my-agents|to"] = "A last day of your own, included, in place of the period. With From empty, everything up to that day.",
        ["/leadership/my-people|usage"] = "Everyone in your organization, only the people who used Copilot between the dates, or only those who did not.",
        ["/leadership/my-people|license"] = "Whether the person holds a Copilot license on the last day of the period or of your dates, with the account enabled.",
        /* Weekly report: the week shown. */
        ["/weekly-report|week"] = "The week to show, Saturday to Friday, named by its days: every week with Copilot use loaded, and every week the email was sent. Sent or failed says how its email went.",
        ["/adhoc/user-usage|usage"] = "Everyone in the scope, only the people who used Copilot between the dates, or only those who did not.",
        ["/adhoc/user-usage|license"] = "Whether the person holds a Copilot license on the last day of the dates, with the account enabled.",
        ["/leadership/my-people|trend"] = "Active days in the second half of the time range against the first half: New (none, then some), Rising (up 25% or more), Steady, Falling (down 25% or more) or Stopped (some, then none). New or rising: those picking Copilot up; falling or stopped: those dropping off.",
        ["/adhoc/user-usage|trend"] = "Active days in the second half of the dates against the first half: New (none, then some), Rising (up 25% or more), Steady, Falling (down 25% or more) or Stopped (some, then none). New or rising: those picking Copilot up; falling or stopped: those dropping off.",
        ["/leadership/my-agents|rel"] = "Which agents to list: those your people created or own (as the agent workbook names them), those your people used over the time range wherever they were built, either, or both.",
        ["/leadership/my-agents|type"] = "The kind of agent: Copilot Studio Lite (made in Microsoft 365 Copilot), Copilot Studio, Microsoft's own, or SharePoint.",
        ["/adhoc/agent-usage|rel"] = "Which agents to list: those people in the scope created or own (as the agent workbook names them), those they used between the dates, or both.",
        ["/adhoc/agent-usage|type"] = "The kind of agent: Copilot Studio Lite (made in Microsoft 365 Copilot), Copilot Studio, Microsoft's own, or SharePoint.",
        /* Admin › Value names: the licenses' product names. */
        ["/admin/values|part"] = "The license's part number, as License pool shows it beside its name (SPE_E5, Microsoft_365_Copilot).",
        ["/admin/values|productName"] = "The name every page shows for that license (Microsoft 365 E5). Empty: remove the name, and show the part number.",
        /* Leadership › Copilot reservations. */
        ["/leadership/reservations|name"] = "The organization's name, as the business knows it.",
        /* Admin › Agent tracker: the list column each field is read from, the review columns. */
        ["/admin/agent-tracker|AgentTrackerMinShared"] = "How many people an agent no tracker row links to must be shared with, by name, before the Agent registry lists it as one to onboard. An agent in a production environment is listed whatever its sharing. A whole number from 1 to 100,000. Empty: 5.",
        ["/admin/agent-tracker|AgentTrackerGroupShares"] = "Yes: an agent no tracker row links to that is shared with a group is listed, whatever the group's size, since the agent workbook does not say how many people a group holds. No: only the people it is shared with by name count. Empty: Yes.",
        /* The Glossary review: its filters, and what a Glossary manager writes. Nobody changes a definition here. */
        ["/glossary-review|status"] = "Where a question or suggestion stands: New (waiting for you), Proposed (a change answers it, not approved yet), Approved (its change waits for a release), Rejected, Answered, or Done (changed in the release named). The person who sent it sees the same words on the Glossary page.",
        ["/glossary-review|subject"] = "What it is about: a term (what a word means), a metric (how a figure is worked out) or a data source (where the data comes from).",
        ["/glossary-review|key"] = "One entry of the glossary, with how many questions and suggestions it has had. Only entries someone asked about are offered.",
        ["/glossary-review|reply"] = "Your answer, up to 2,000 characters. The person reads it on the Glossary page, under Your questions and suggestions.",
        ["/glossary-review|reason"] = "Why it is not taken up, or why the change is rejected, up to 2,000 characters. For a question or suggestion, the person reads it on the Glossary page as the reply.",
        ["/glossary-review|note"] = "Anything to record with the approval, up to 2,000 characters. Readers never see it.",
        ["/glossary-review|entry"] = "The term, metric or data source whose wording should change.",
        ["/glossary-review|field"] = "The part of the entry the new wording is for: the short meaning (at most 170 characters, about two lines), the longer text, the examples (one a line), the status (agreed or proposed), or, for a metric or a data source, one of its own fields.",
        ["/glossary-review|text"] = "The wording proposed, in plain words for business readers. It is not shown to readers: an approved change is made in the product, in a release.",
        ["/leadership/wins|status"] = "Show the wins with one status: validated, awaiting validation (claimed or under review), or rejected.",
        ["/leadership/wins|team"] = "Show one team's wins, as the list names the team.",
        ["/admin/business-wins|Title"] = "The display name of the list column holding the win in a line (Title, on most lists). Needed: a row without it is left out.",
        ["/admin/business-wins|UseCase"] = "The display name of the list column holding what Copilot was used for. Empty: not read.",
        ["/admin/business-wins|Team"] = "The display name of the list column holding the team that had the win. Teams with a validated win counts these. Empty: not read.",
        ["/admin/business-wins|AgentId"] = "The display name of the list column holding the agent's ID in the tenant, where the win came from an agent; several separated by semicolons. Empty: not read.",
        ["/admin/business-wins|CopilotApp"] = "The display name of the list column holding the Copilot app used, such as Teams or Word. Empty: not read.",
        ["/admin/business-wins|Outcome"] = "The display name of the list column holding what changed, in words. Empty: not read.",
        ["/admin/business-wins|ValueType"] = "The display name of the list column holding the kind of value: time, quality, risk, revenue or cost. A kind only; no money amount is read. Empty: not read.",
        ["/admin/business-wins|Amount"] = "The display name of the list column holding the number the team gives. Read only with a unit of hours a year, hours once, a count or a percent. Empty: not read.",
        ["/admin/business-wins|Unit"] = "The display name of the list column holding the amount's unit: Hours a year, Hours once, Count or Percent. Any other unit leaves the amount out. Empty: not read.",
        ["/admin/business-wins|AchievedDate"] = "The display name of the list column holding the date the win happened. Empty: not read.",
        ["/admin/business-wins|Status"] = "The display name of the list column holding the win's status. The statuses below say what each word means. Empty: every win is claimed.",
        ["/admin/business-wins|ValidatedBy"] = "The display name of the list column holding who validated the win, a person column or a sign-in. Empty: not read.",
        ["/admin/business-wins|ValidatedDate"] = "The display name of the list column holding the date the win was validated. A win counts as validated only with this date. Empty: no win counts as validated.",
        ["/admin/business-wins|Evidence"] = "The display name of the list column holding a link to the evidence. Empty: not read.",
        ["/admin/business-wins|MetricRefs"] = "The display name of the list column holding the numbers of the metrics the win bears on, such as M-210, separated by semicolons. Empty: not read.",
        ["/admin/business-wins|SubmittedBy"] = "The display name of the list column holding who added the win (Created By, on every list). Empty: not read.",
        ["/glossary|scope"] = "What the owner answers for: the whole directory, one section (its terms and metrics), or one entry. An entry's own owner comes first, then its section's, then the whole directory's.",
        ["/glossary|entry"] = "For one entry only: its number, such as T-012, M-210 or D-03. Left empty for the whole directory or a section.",
        ["/glossary|owner"] = "The team or role that answers for the entries' wording and keeps them current, up to 200 characters. Not a person's name, so the directory still holds when people change jobs.",
        ["/glossary|contact"] = "Optional: where readers reach the owner, such as a shared mailbox or a channel, up to 256 characters.",
        ["/glossary-review|why"] = "Why it should change: what readers found unclear, or what the old wording got wrong.",
        ["/glossary-review|items"] = "The numbers of the readers' questions and suggestions this change answers, about the same entry, such as 12, 15. They follow it: Proposed, then Approved, then Done with the release.",
        ["/glossary-review|ids"] = "The numbers of the approved changes the release carried, such as 3, 7, 12: those Claude reported as done. It starts with every approved change.",
        ["/glossary-review|release"] = "The release that carried them, as its number (4.0.1).",
        ["/admin/agent-tracker|AgentName"] = "The display name of the list column holding the agent's name, which the nightly read matches to the tenant's agents where no agent ID is given (Title, on most lists). Needed. Empty: not read.",
        ["/admin/agent-tracker|AgentId"] = "The display name of the list column holding the agent's ID in the tenant: several copies, one for each environment, separated by semicolons. A row with an ID links by it; one without, by name. Empty: not read.",
        ["/admin/agent-tracker|Environment"] = "The display name of the list column holding the platform or environment the agent is built in, as the list records it. Empty: not read.",
        ["/admin/agent-tracker|TechnicalOwner"] = "The display name of the list column holding the person who builds and runs the agent, as a sign-in (UPN) or a person column. Compared with the agent's owner. Empty: not read.",
        ["/admin/agent-tracker|BusinessOwner"] = "The display name of the list column holding the person in the business accountable for the agent, as a sign-in (UPN) or a person column. Empty: not read.",
        ["/admin/agent-tracker|BusinessArea"] = "The display name of the list column holding the part of the business the agent serves. The registry filters on it. Empty: not read.",
        ["/admin/agent-tracker|UseCase"] = "The display name of the list column holding what the agent is for, in a sentence. Empty: not read.",
        ["/admin/agent-tracker|Category"] = "The display name of the list column holding the kind of agent. Categories the rules leave out are not counted in the value and reuse measures. Empty: not read.",
        ["/admin/agent-tracker|LifecycleStage"] = "The display name of the list column holding where the agent is in onboarding (Intake, Build, Production, Retired). The rules say which stages mean production and which close a row. Empty: not read.",
        ["/admin/agent-tracker|Wave"] = "The display name of the list column holding the onboarding wave or batch the agent is in. Empty: not read.",
        ["/admin/agent-tracker|AssignedTo"] = "The display name of the list column holding who in the center of excellence is working the row. Empty: not read.",
        ["/admin/agent-tracker|SharedUsers"] = "The display name of the list column holding how many people the agent is shared with, as the list records it. Compared with the people the tenant shares it with. Empty: not read.",
        ["/admin/agent-tracker|QualifiedIntakeDate"] = "The display name of the list column holding the day the request was accepted as qualified. Qualified demand and time to production count from it. Empty: not read.",
        ["/admin/agent-tracker|ProductionDate"] = "The display name of the list column holding the day the agent went into production. Time to production ends on it. Empty: not read.",
        ["/admin/agent-tracker|ExpectedHours"] = "The display name of the list column holding the hours a year the agent is expected to save. Value defined counts the rows that give it. Empty: not read.",
        ["/admin/agent-tracker|ValueMeasure"] = "The display name of the list column holding how the value will be measured. Empty: not read.",
        ["/admin/agent-tracker|ValidatedHours"] = "The display name of the list column holding the hours a year the business has confirmed the agent saves. Empty: not read.",
        ["/admin/agent-tracker|ValidatedAmount"] = "The display name of the list column holding the financial value a year the business has confirmed, in your currency. Empty: not read.",
        ["/admin/agent-tracker|BenefitType"] = "The display name of the list column holding the kind of benefit (time saved, cost avoided, revenue). Empty: not read.",
        ["/admin/agent-tracker|ValidatedBy"] = "The display name of the list column holding who confirmed the value. Empty: not read.",
        ["/admin/agent-tracker|ValidatedDate"] = "The display name of the list column holding when the value was confirmed. Empty: not read.",
        ["/admin/agent-tracker|ReusedAsset"] = "The display name of the list column holding the reuse catalog asset the agent was built from. Reuse rate counts the rows that give one. Empty: not read.",
        ["/admin/agent-tracker|EstimatedBuildHours"] = "The display name of the list column holding the hours building the agent would take without the reused asset. Empty: not read.",
        ["/admin/agent-tracker|ActualBuildHours"] = "The display name of the list column holding the hours building it took. Delivery hours avoided is the estimate less the actual. Empty: not read.",
        ["/admin/agent-tracker|LastReviewDate"] = "The display name of the list column holding the day of the agent's last lifecycle review. Empty: not read.",
        ["/admin/agent-tracker|NextReviewDate"] = "The display name of the list column holding the day of its next review. Empty on a row: the review interval after the last review, or after the production date. Empty: not read.",
        ["/admin/agent-tracker|NextAction"] = "The display name of the list column holding what is to be done next for the row. Empty: not read.",
        ["/admin/agent-tracker|ActionOwner"] = "The display name of the list column holding who is to do it, as a sign-in (UPN) or a person column. Empty: not read.",
        ["/admin/agent-tracker|DueDate"] = "The display name of the list column holding when it is due. Empty: not read.",
        ["/admin/agent-tracker|GovernanceStatus"] = "The display name of the list column holding the governance status the list records, shown as it is. Empty: not read.",
        ["/admin/agent-tracker|ExceptionApproved"] = "The display name of the list column holding whether an exception to the required reviews was approved (Yes or No). Empty: not read.",
        ["/admin/agent-tracker|ExceptionApprover"] = "The display name of the list column holding who approved the exception. Empty: not read.",
        ["/admin/agent-tracker|ExceptionReason"] = "The display name of the list column holding why the exception was given. Empty: not read.",
        ["/admin/agent-tracker|ExceptionExpires"] = "The display name of the list column holding the day the exception ends. After it, the agent no longer counts as compliant by it. Empty: not read.",
        ["/admin/agent-tracker|control"] = "A review column's display name, as the list shows it (Security review, Data protection review). Each row's answer to it is read each night.",
        ["/admin/agent-tracker|required"] = "Ticked: an agent in production must meet this review to count as compliant. Unticked: it is read and shown, not required.",
        /* Agents › Agent sharing by month: the two months and what changed between them. */
        ["/agents/sharing|from"] = "The month to measure from: the baseline. Its sharing is as the last load of the agent workbook in that month had it.",
        ["/agents/sharing|to"] = "The month to compare with it. The month under way is the latest load so far.",
        ["/agents/sharing|change"] = "Now shared: shared with nobody in the first month, with someone in the second. Shared with more or fewer: a count of people or groups rose or fell. Shared differently: one rose and another fell.",
        /* Agent onboarding › Agent registry: the filters. */
        ["/agents/registry|on"] = "On the tracker: its rows. Not on the tracker: agents in production or shared with people that no row links to.",
        ["/agents/registry|stage"] = "The lifecycle stage the tracker gives the row.",
        ["/agents/registry|category"] = "The category the tracker gives the row.",
        ["/agents/registry|area"] = "The business area the tracker gives the row.",
        ["/agents/registry|status"] = "Not found: no agent matched. Quarantined: as the agent workbook says. No owner: the workbook names none, or the one it names is not in the directory or is disabled. In production: a copy is in a production environment. Else In build.",
        ["/agents/registry|match"] = "How the nightly read linked the row to the tenant's agents: by agent ID, by name and owner, by name alone, a name several agents share, or none.",
    };

    [GeneratedRegex(@"^\d+\.\d+\.\d+:\s*")]
    private static partial Regex Release();

    /// <summary>A setting's description as a tip: without the release it was added in.</summary>
    public static string FromDescription(string description) => Release().Replace(description.Trim(), "");

    /// <summary>The tips for one page: its settings' descriptions, then the fixed ones, the page's own first.</summary>
    public static IReadOnlyDictionary<string, string> For(string? path, IEnumerable<(string Name, string? Description)> settings)
    {
        var tips = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, description) in settings)
            if (!string.IsNullOrWhiteSpace(description)) tips[name] = FromDescription(description!);
        foreach (var (key, text) in Fixed)
        {
            var bar = key.IndexOf('|');
            if (bar < 0) tips.TryAdd(key, text);
            else if (string.Equals(key[..bar], path?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) tips[key[(bar + 1)..]] = text;
        }
        return tips;
    }
}
