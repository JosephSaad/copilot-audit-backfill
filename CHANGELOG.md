# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project
adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [4.1.0] - 2026-12-22

Who answers for each definition, and what Copilot changed for the business. Every term, metric and data source in the
Reporting Directory can now name its owner, and the wins teams report go on a SharePoint list that the nightly run reads
into a new Leadership page, kept apart from usage.

**Install over 4.0.0 (or 4.0.1).** The database changes: run `.\Install-CopilotAudit.ps1 -Dashboard` (or, building from
source, the two schema scripts in SSMS as docs\BUILD-FROM-SOURCE.md says), then build and deploy the dashboard to every
web server, or apply the change bundle with Split-ChangeBundle.ps1 and build. To read the wins list, add
`BusinessWinsList` (and `BusinessWinsSiteUrl` if the list is not on the agent onboarding tracker's site) to
`copilot-audit.settings.psd1`; the list's owner runs `tools\Add-BusinessWinColumns.ps1` once to add its columns. Then run
`tools\Test-CopilotUpgrade.ps1`, and open Admin > Health > Web servers to see every web server on 4.1.0. The site's
start-up file and its project file are not in this release.

### Added

- **Owners on the Reporting Directory.** The Glossary page has an *Owners* tab. A Glossary manager sets who answers for
  the whole directory, a section, or one entry by its number: a team or a role, with an optional contact such as a
  shared mailbox. An entry's own owner comes first, then its section's, then the whole directory's; each entry shows its
  owner and where it was set, in Terms on this page too. *Every entry and its owner* lists those waiting for one first,
  and downloads as CSV. Owners are kept in the database (`dash.DirectoryOwner`), so setting one needs no release; each
  change is in the audit log.
- **Leadership > Business wins** (`/leadership/wins`). The wins teams report Copilot gave them, read each night from a
  SharePoint list the business keeps: *Validated business wins*, *Validated hours a year*, *Teams with a validated win*
  and *Wins awaiting validation*, validated hours by team, wins by status, and the list with filters, a CSV and each
  win's outcome, metrics and evidence. A win counts as validated only when the list says so and gives the date it was
  validated. Amounts are hours (a year or once), counts or percents: no money amount is read. Claimed wins are shown
  apart and never added into any usage, adoption or license figure. Organization-level access only; who submitted and
  validated a win shows only to those who see names in Leadership, never in privacy mode. An agent's detail page says
  how many wins name it.
- **Admin > Business wins list.** Which list column each field is read from, by its display name, and which statuses
  mean validated, under review and rejected; the last load says what it could not read.
- **`tools\Import-BusinessWins.ps1`**, run by the nightly pipeline after the agent onboarding tracker when
  `BusinessWinsList` is set; `-Path` loads the list's CSV export by hand. It refuses a load that drops more than
  `BusinessWinsMaxDropPercent` (15) of the wins, like the tracker's read. **`tools\Add-BusinessWinColumns.ps1`** adds the
  list's columns where they are missing; it only adds, and `-WhatIf` lists what it would add.
- **The directory's new entries** (4.1.0): T-216 *Entry owner*; a new section, *Business value*, with T-217 *Business win*,
  T-218 *Claimed win* and T-219 *Validated win*; metrics M-361 to M-364; and data source D-20 *Business wins list*. The
  business-value entries are *Proposed* until the Center of Excellence agrees them.

### Fixed

- **Admin > Agent tracker could not save under the site's own database role.** The role had no right to change the
  tracker's column and rule tables, so a save worked only where the site's account owned the database. The schema
  script now grants it.

### Known limits

- The Word Reporting Directory is built from the product's files and does not list owners: download them from the
  Owners tab.
- The SharePoint read was tested with the list's CSV export and the import's own tests, not against a live SharePoint
  list; the client's tracker site, app permissions and column names are untested.
- A list loaded from its CSV export gives *Submitted by* as SharePoint's display name, not the sign-in; the nightly
  SharePoint read gives the sign-in.
- Not tested: the client's data and directory, IIS and Kerberos, a screen reader on the new pages.

## [4.0.1] - 2026-12-22

Finding a person and reading their license. Every box that takes a person now finds them by a first name, a last name or
an email address, and a person's record says plainly whether they hold a Copilot license today.

**Install over 4.0.0 (or 3.9.19, or 3.9.18 with 4.0.0's steps).** No database step: build and deploy the dashboard to
every web server (docs\BUILD-FROM-SOURCE.md), or apply the change bundle with Split-ChangeBundle.ps1 and build. Then run
`tools\Test-CopilotUpgrade.ps1`, and open Admin > Health > Web servers to see every web server on 4.0.1. The site's
start-up file and its project file are not in this release.

### Added

- **Find a person by their email address.** Every box that takes a person (Person record, Compare two teams, Admin >
  Access, an agent's owner, a manager's digest, the leader views) matches the start of the email address from the
  directory loaded from Active Directory, as well as the first name, the last name and the sign-in: *bill* finds William
  Smith whose address is bill.smith@. The Workbench's *Search everyone in Active Directory* does the same.
- **Each person offered shows their department and email address**, so it is clear why a name matched what was typed.

### Changed

- **Person record shows Copilot license, not Licensed since.** The field says *Licensed* with since when, *Not licensed*,
  or *Not known* (the license tool has not read them yet), never a blank: a blank read as a license with no date. A
  license held on a disabled account says so. The folded record adds *Copilot license today*, and its *Licensed since*
  says why there is no date. The Workbench's page for a line's seat holder shows the same.

### Fixed

- **A last name found nothing.** The search matched last names, but the box used the browser's own suggestion list,
  which kept only the names that begin with what was typed. The box now has its own list: arrow keys move through it,
  Enter or a click chooses, Escape closes it. The group box in Admin keeps the browser's list.

### Known limits

- The email address comes from the directory loaded from Active Directory (`audit.UserDirectory`); where it is not
  loaded, or the site's account may not read it, a person is found by name and sign-in only (Install-CopilotInsights.ps1
  grants it when the table is there). An address matches from its start, not from a word inside it.
- Not tested: the client's data and directory, a screen reader with the new list, IIS and Kerberos.

## [4.0.0] - 2026-12-22

A release about words. Every figure, column, chart, weekly email row and Power BI measure now has one meaning, written
once for business readers and shown behind its (i) icon: the same word means the same count everywhere, and a label that
meant two things was renamed. Behind the words are a **Reporting Directory**: a glossary of 215 terms, a metric
directory of every figure (how it is calculated, who is counted, which days, from which data) and a data directory of
the 19 data sources, each entry with a permanent number (T-012, M-210, D-07) and its history. Readers can ask about a
definition or rate it, and the Center of Excellence reviews what they say in a new **Glossary manager** role; nobody
changes a definition in the dashboard, so the reports and their definitions cannot drift apart.

**Install over 3.9.19 (or 3.9.18).** One database step, additive: on the job server, with the nightly task disabled,
run `Install-CopilotAudit.ps1 -Dashboard` (the glossary's feedback tables `dash.GlossaryFeedback`,
`dash.GlossaryRating` and `dash.GlossaryProposal`, the *Glossary manager* role, the retention step and its setting,
the grants). The Workbench database does not change. Copy `tools\Send-CopilotWeeklyReport.ps1` to the job server: the
weekly email takes its new words from the next send. Build and deploy the dashboard to every web server
(docs\BUILD-FROM-SOURCE.md), or apply the change bundle with Split-ChangeBundle.ps1 and build; the glossary's files
(`docs\glossary.json`, `docs\metrics.json`, `docs\sources.json`) are built into the dashboard, so the bundle must place
them before the build. Then run `tools\Test-CopilotUpgrade.ps1`, and open Admin > Health > Web servers to see every web
server on 4.0.0. Give the Center of Excellence the *Glossary manager* role in Admin > Access. The site's start-up file
and its project file are not in this release.

### Added

- **The (i) icons say what a word means, in two lines.** Every label with an information icon carries its term: a
  short meaning, then *More* for the longer explanation and examples. Only the page's own words are offered.
- **Every headline figure says how it is calculated.** *How it's calculated* under a figure opens its metric: the
  calculation, who is counted, which days, its data sources and its examples.
- **Terms on this page.** One button on every report lists the page's metrics, then its terms, then others found by
  searching; each entry links to the Glossary page.
- **The Glossary page**, pinned to the top bar: five tabs, *Terms*, *Metrics*, *Data sources*, *Processes* and *What
  changed*, by section, with search. Typing a number (`M-210`, `metric 210`, `t 12`) finds its entry.
- **Permanent reference numbers.** Terms T-001 to T-215, metrics M-001 to M-360, data sources D-01 to D-19. A number
  is never reused; a new entry takes the next number above the highest ever used. They appear on the page, in the panel,
  in every CSV (*Ref*), in the Word document, in the Power BI measure descriptions and in the file for Claude.
- **History on each entry.** "First published in 4.0.0", then each change: the release, what it said before, why, and
  the approved change behind it. *What changed* lists every change by release.
- **Targets on their metrics.** Adoption, Share of people using Copilot and People using Copilot show the adoption goal
  set in Admin > Targets and assumptions; Licenses assigned, Bought, not assigned and Provisioned capacity under-used show
  their thresholds. *Metrics with a target* lists them. Targets are set where they always were.
- **Ask, suggest and rate.** Under every entry, anyone signed in can answer *Was this clear?* (Useful, Not useful or
  Vague; one vote a person an entry) and ask a question or suggest a better definition, explanation or example (up to
  2,000 characters, 20 a day). They see the reply and where their item stands on the Glossary page.
- **Glossary review, for the Center of Excellence** (`/glossary-review`, the *Glossary manager* role; full
  administrators have it). Answer or reject questions and suggestions; propose a new wording for any field of an
  entry; another Glossary manager approves or rejects it (nobody approves their own); *Approved changes* compiles them
  as a CSV, a printed page and **Download for Claude**, a file a release applies with
  `tools\dev\glossary\apply_changes.py`; *Mark done in a release* closes them. *Entries by rating* lists the least clear
  first. Every action is audited; privacy mode hides sign-ins.
- **Processes.** The steps from a reader's question to a released change, who does each, how to answer "what does
  M-210 mean", how to add or retire an entry, and what is never done: on the Glossary page, in Help, and as section 4 of
  the Word document (`docs\REPORTING-DIRECTORY-PROCESS.md`).
- **REPORTING-DIRECTORY.docx**, built with every release: 1 Definitions and terms, 2 Metrics and targets, 3 Data
  sources, 4 Processes, then What changed.
- **A retention setting for readers' questions.** Admin > Privacy and retention > *Data retention* > *Keep who sent a
  settled glossary question*: past the days set, an answered, rejected or done item keeps its text and answer but no
  longer names who sent it or the page it came from. 0, the default, keeps them.

### Changed

- **Renamed, so one word means one thing** (the old words stay findable in the glossary under *also called*):
  - *Copilot license* is the license's one name: Premium licenses → **Copilot licenses held**; Upgrade to Premium →
    **Give a Copilot license**; *Premium use* means use that needs the license. "Seat" stays only in Seat Management and
    for GitHub: Seats under contract → **Licenses under contract**, Seats to renew → **Licenses to renew**, Price a seat
    a month → **Contract price a license a month**.
  - Reservations are one thing in Copilot reservations and Seat Management: Reserved seats → **Reserved licenses**;
    Seats assigned and Licenses held (allocated) → **Licenses held against reservations**; Seats purchased → **Copilot
    licenses bought**; Seats over reservation and Allocation over reservation → **Licenses over reservation**; Unused
    reserved seats and Unused reserved capacity → **Reserved, not held**; Seat chargeback and Monthly chargeback →
    **Month charge**.
  - Licensed today → **Licensed at period end** (Licensing, Ad hoc); Unused spend → **Spend on licenses not used in the
    period**; Licenses to take back → **Licenses to revoke**; Heavy Copilot Chat users → **Heavy users without a
    license**; Unlicensed Copilot Chat users → **Copilot Chat users without a license**; Policy breaches → **Licenses on
    non-person accounts**; Licenses assigned (License changes) → **Assigned in the period**; Suite moves: saving a month
    → **Suite moves: possible saving a month**; New joiners → **New license holders**.
  - A week is Saturday to Friday, so a rolling week says so: People using Copilot this week and Used Copilot in the last
    7 days → **Active users, last 7 days**; Interactions this week → **Interactions, last 7 days**; New agents this week
    → **New agents, last 7 days**; Adoption this week → **Adoption, last 7 days**.
  - Board pack: one Adoption only, with **People using only Copilot Chat** (was Free-only adoption and Free only);
    Hours saved (estimate) → **Time saved (estimate)**; Return on the spend → **Return on AI spend**.
  - Enablement: Not started → **No use in the period** (a saved link with the old segment still opens it);
    Conversations, not one-off questions → **Sessions with a follow-up**; a training *Session* → **Training session**.
    Adoption's onboarding: Not started yet → **Not used yet**.
  - Security and compliance: All signals and With a security signal → **Flagged interactions**; Agents shared →
    **Sharing changes**; Admin actions on agents → **Agents blocked or deployed by an administrator**; Data-loss check
    deferred → **Data loss checks deferred**.
  - Credit chargeback: Charged to lines of business → **Charged to credit groups**, and its line of business is a
    **Credit group**; the AI apps resource map's Line of business → **Owning team**. *Line of business* is used only in
    Seat Management, where No LOB → **No line of business**.
  - Metric names: an agent page's Used and Not used → **Agents used** and **Agents not used**; Interactions through an
    agent → **Through an agent**; Foundry's Accounts → **Foundry accounts**.
  - CSV downloads use the new headings: a script or workbook that reads a column by its old heading needs the new one.
- **The weekly email speaks the glossary's words.** Its heading is **Copilot use and security**; its rows are **People
  given Copilot**, **Active users**, **Interactions** and **Security flags**; its columns **With a license** and
  **Without a license**; its charts and the workbook's *Weekly* and *Notes* sheets follow. A line links to the terms
  (`<DashboardUrl>/weekly-report#terms`) where the dashboard's address is set. It stays as short as it was. Weeks already
  sent show on the Weekly report page in the words they were sent with, and `-ImportKept` reads both layouts.
- **Power BI measures renamed** (their lineage tags are kept, so visuals keep them; a report of your own that names a
  measure in DAX needs the new name): Active licensed users → **Active licensed people**; Licensed users → **Licensed
  people**; Licensed users not using Copilot → **Licensed people with no use in the period**; Premium share → **Premium
  use share**; Rank by premium use → **Rank by Premium use**; Web-grounded interactions → **Web searches**; Licenses
  added → **Licenses assigned in the period**; Resources read → **Files read**; Blocked resources → **Blocked files**;
  Copilot seats bought → **Copilot licenses bought**; Copilot seats assigned → **Licenses assigned**. Every measure's
  description is its term's or metric's short meaning, with its number.
- **Power BI counts license holders as the dashboard does:** *Licensed people*, *Active licensed people*, *Adoption %*
  and *Licensed people with no use in the period* count accounts enabled in the directory. They counted disabled
  accounts too, so Power BI's Adoption read lower than the dashboard's.
- **Unused means one thing for every product:** no use on the data's last day or the unused-after days (28 unless
  changed) before it, counted in whole days from each product's own data. GitHub Copilot seats count from the day the
  seat list was read, in whole days (they counted to the hour); Power BI, Power Apps and Power Automate licenses count
  from their own activity export's day (they counted from the Copilot data's), and a holder with active days but no
  last-use time is not idle; Costs and savings, License optimization, Suites and the GitHub pages agree.
- **Ad hoc's Licensed at period end** counts holders on the last day of the dates chosen (it took the latest license
  day), and its help says the account is enabled today, as every license list counts.
- **Glossary manager** is a new role in Admin > Access, and a role a profile can carry.

### Fixed

- **A heading that only shared a word with a term borrowed its meaning:** a GitHub team was explained as an org-chart
  team, an AI gateway's calls as Purview's messages, an Azure resource as an AI app, a budget's period as the page's
  dates, and Bought and Assigned on every product's license row as Copilot licenses. They show no term, or the right one.
- **Unused licenses said "today's licenses"** while counting the data's last day; the guide's description of My people's
  usage said "today" for the license it counts at the end of the dates.
- **The figure-link check** still looked for Seats to renew.
- **Ad hoc reporting's Licensed since, for past dates,** showed the day today's license began even when that was after
  the dates chosen (a license taken away and given again). It is blank then.
- **The leaderboard by country, division or office** named its highest and lowest cards by department; they name the
  grouping shown. Admin > Privacy and retention's *Retention* panel is *Data retention*, so it is not read as people
  coming back to Copilot.

### Known limits

- Whether an account was enabled is known only for today: a license list for a past period counts holders whose
  account is enabled today (unchanged; now said on the page).
- The unused rule compares the data's last day in the reporting time zone with last-use times in UTC, so a use late in
  the evening near the boundary can fall a day either side.
- The vote limit (Useful, Not useful, Vague) is counted on each web server, not across them.
- Not tested: the client's data and directory, a real load balancer, IIS and Kerberos, Power BI Desktop opening the
  regenerated model, and Word opening REPORTING-DIRECTORY.docx beyond the build's own check.

## [3.9.19] - 2026-12-21

A release for leaders and the people who help them: *My people's usage* says how each person uses Copilot, not just how
much; a leader can let one of their people see their organization, and an administrator can let anyone; the weekly
email is on a page of its own, with every week before it as it was emailed; a line of business's seat admins can open
the people who hold its seats; and every list of people says since when each person has been licensed.

**Install over 3.9.18.** Two database steps, both additive. On the job server, with the nightly task disabled, run
`Install-CopilotAudit.ps1 -Dashboard` (the Copilot database: `dash.OrgDelegation`, `audit.WeeklyReportSnapshot`, the
*Weekly report* role, the grants). Then run `070-seats.sql` on the Workbench database in SSMS, or
`Deploy-Database.ps1` again (the seat spans). Copy `tools\Send-CopilotWeeklyReport.ps1` to the job server, so the
weekly email keeps what it sends, and run it there once with `-ImportKept`
(`powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Send-CopilotWeeklyReport.ps1 -ImportKept`): it sends
nothing, and keeps each week already emailed from what its scheduled send left in `reports\<week>\` (the email itself,
and the figures from a workbook laid out as 3.9.15 and later write it), so the Weekly report shows those weeks as they
were emailed. Files a test or a resend wrote again that week are refused: save that week's scheduled email from a
mailbox as .eml and run `-ImportKept -Email <file.eml>` (docs\WEEKLY-REPORT.md). It prints one line a week
(`2026-12-04: kept as emailed, the figures and the email itself, from ...`) and a total (`Kept 3 emailed weeks; 0
not.`); run again, it keeps nothing twice. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md), or
apply the change bundle with Split-ChangeBundle.ps1 and build; the Governance worker takes the seat spans from its
next build. Then run `tools\Test-CopilotUpgrade.ps1`, and open Admin > Health > Web servers to see every web server on
3.9.19. The site's start-up file and its project file are not in this release.

### Added

- **My people's usage says how each person uses Copilot.** New columns, each with an information icon that says what
  it counts: *Licensed since*; *Weeks active* ("n of N" whole Saturday-to-Friday weeks with a day of use); *Active
  days per week*, *Interactions per active day* and *Interactions per week*; interactions in *Outlook*, *Teams*,
  *Word*, *Excel* and *PowerPoint*, grouped as the apps pages group them; *Agent interactions*, as the agents pages
  count them; and *Heavy user* (the heavy-user rule on the last 30 days loaded). Ad hoc reporting's *User usage* has
  the same columns, as it runs the same list.
- **Trend: who is picking it up and who is dropping off.** Active days in the second half of the dates against the
  first: *New* (none, then some), *Stopped* (some, then none), *Rising* (up 25% or more), *Falling* (down 25% or
  more), *Steady* between. A filter shows one trend, *New or rising*, or *Falling or stopped*, and a sort puts new and
  rising first.
- **A week at a time in the download.** The CSV of My people's usage has a column for each whole week, the last 26 at
  most, with the person's active days that week.
- **My people's agents lists the agents your people use, not only those they made.** It has Ad hoc reporting's
  *Agents* choice, with *Created, owned or used* as its default, so an agent built elsewhere that your people used is
  listed with how many of them used it, how often and when last.
- **A leader can share their organization with one of their own people.** *Who can see your organization*, a new panel
  on My people's usage, shares the leader's view with someone inside their organization for 7 to 90 days. That person
  then sees My people's usage, My people's agents and Person details as the leader sees them, and nothing else. The
  leader sees every view of their organization, theirs and administrators', can renew or end their own, and can
  download the list.
- **An administrator can share any leader's organization with anyone.** Admin > Access > *Organization views* gives a
  view with a required reason, which the leader sees, for at most 90 days. It lists every view, with search, sort and
  download, and ends any of them.
- **The pages say whose organization they show.** A shared view reads *Viewing <leader>'s organization*, with the three
  pages and a way back to your own; someone with several views chooses among them on the start page and on the pages.
- **The weekly report on a page: the Weekly report section, and a role of the same name.** The page shows the weekly
  email's table, the line under it, its two charts and its notes, exactly as the email shows them, for any week you
  choose (the week of the last email first). *Previous weeks* lists each week, whether it was emailed (Sent, Failed or Not sent) and
  when. Downloads: the week as an Excel workbook with the email's Summary, Weekly and Notes sheets (no charts), and
  CSVs. The role opens this section only; full administrators see it too. Grant it in Admin > Access or Access
  profiles, or with `Invoke-CopilotMaintenance.ps1 -Task GrantRole -Role WeeklyReport`.
- **A past week shows exactly what was emailed.** The weekly email now keeps what it sent, in
  `audit.WeeklyReportSnapshot`, after a real send only (never `-Preview` or `-To`): the figures and its words (the line,
  the notice, the notes, the stories quoted). `Send-CopilotWeeklyReport.ps1 -ImportKept` keeps the weeks emailed
  before this release from the workbooks their sends left. A week with no copy is worked out from today's data, and
  says in one line that it may differ from the email. The page draws the email's charts as the email does (its axes,
  colors, legend order and a value on every point) and shows every count as the email does.
- **Seat holder details: a line of business's seat admins open its people.** A new page, from a holder's name on the
  seat pages, shows one holder's directory and license record, days active, use over time and each interaction with
  its app, agent and web search, with a CSV, and none of Person record's compliance details. A line's business owner,
  seat admins and a shared service's owner see only the days that person held a seat in their lines; the central seat
  roles see the whole period for any holder. Everyone else is refused, in words that do not say whether the sign-in
  exists.
- **The Workbench keeps who held a seat, day by day.** Every seat read records spans of days per line of business in
  `intg.SeatHolderSpan`, so Seat holder details knows who held a seat earlier in the period.
- **Licensed since in every list of people.** The same meaning, help and date format everywhere: since when the person
  has held the Microsoft 365 Copilot license they hold today, blank for someone without one. It sorts with blanks last
  either way and is in each download. The Workbench's seat reports use the Workbench's own date, as its Seats list
  does.
- **The top bar stays at the top.** On a window wider than 900 px the bar stays put as the page scrolls; the list of
  reports, a section's panel, pinned notices and jumps to a part of a page start below it. On a narrower window, and on
  paper, it scrolls away as before.

### Changed

- **The weekly email: only the scheduled send is the week's email of record.** It alone keeps the week's copy and
  writes `reports\<week>\`; a test (`-To`), a resend (`-Force`) or another run by hand writes its own
  `test-`, `resend-` or `manual-<yyyyMMdd-HHmmss>` folder, and a resend never changes the week's recorded send. Each send
  records how it counted the people rows and whether it was the scheduled one, and `-IncludeDisabledUsers` is another
  name for `-IncludeDisabled`. The weekly email's chart numbers are drawn the same whatever the server's language.
- **Person record reads from the top down.** The headline figures and who the person is (name, sign-in, department,
  manager, job title, licensed since, last used) come first, then their use over time, then the interactions. The
  whole directory and license record, with its history, is folded at the foot. Person details, built on it, has the
  same layout.
- **A holder's name on the seat pages leads to the best page you may open:** Person record where you may open it, else
  Seat holder details where you manage the holder's line, else plain text. The seats proposed for reclaim, the seats
  no line claims, Detailed audit and Duplicate review now link names too.
- **The My people's usage email has Licensed since in place of Sessions,** to stay within seven columns. The My
  people's agents email gains *Created or owned in your organization*, and, as the list's default changed, it now
  holds agents your people only used.
- **On a narrow screen a wide list keeps its first column in view** while the rest scrolls sideways.
- **Faster at scale.** My people's usage at 210,000 people answers in about 2 s for any period (was 4 to 5.5 s), with
  the same figures; its CSV is about a third faster. Person record and Person details read one page of interactions
  at a time, not the person's whole period (a first visit 1.2 to 1.6 s, was up to 15 s). The weekly report's
  procedure, which the email and the page both run, takes 1.2 to 1.7 s for 13 weeks (was 4 to 11 s) and returns
  exactly the same figures.
- **Charts make room for counts in the millions:** the axis labels are shown whole beside the axis.
- **The audit log says whose organization a page showed.** A view, download or refusal through a shared view is logged
  with the leader's organization and the view's number; every share, renewal and end is logged as a change.

### Fixed

- **Large lists no longer hold every row to count them.** My people's usage and User usage counted their rows with a
  copy of the whole list (about 640,000 worktable pages for 210,000 people); the count now comes with the totals.

### Known limits

- **A shared view opens three pages only:** My people's usage, My people's agents and Person details. It does not
  cover email subscriptions, name lookups or other sections, it cannot be passed on, and it ends at most 90 days
  after it is given or renewed.
- **A leader's own share follows the leader.** It stops when the person moves out of the leader's organization, when
  the leader can no longer open their own lists, or when either account is disabled ("Not in force: account
  disabled"); enabled again before its end date, it works again. An administrator's share does not depend on the
  leader's lists.
- **A leader who can no longer open My people's usage cannot see the administrators' views of their organization**
  there; administrators still see and end them in Admin > Access > Organization views.
- **Seat holder details counts past seats from the upgrade.** Until the first seat read after `070-seats.sql` has run,
  a line's seat admins open only today's holders, for today. A span keeps the sign-in the person had at the time.
- **The Weekly report's downloaded workbook has no charts.** They are on the page and in the email.
- **Lists of people without a license have no Licensed since column:** Demand for licenses, Better with a license, the
  rollout waves and the *Give to* side of the Swap list.
- **Speed at 210,000 people and 160 million interactions,** first visit with the query cache off, on the lab server:
  every page's median 0.42 s; My people's usage about 2 s for every period and 3 to 3.6 s for dates of your own over
  about 500 days (up to 4.5 s while the server is busy); its CSV of 210,000 rows 4 to 8 s; Person details 1.2 to
  1.6 s; a worked-out week of the Weekly report 1.5 to 2.8 s, a kept week 0.15 s. With the cache on, as the site
  runs, a page seen before answers in well under a second.
- **Not checked live:** Licensed since on the Workbench seat reports and Copilot Studio lists (the test databases had
  no Workbench seats); Entra groups for a leader's share (no Graph in the lab).

## [3.9.18] - 2026-12-13

A usability release: names in a list open their details, every report ends with the reports most often opened next,
and several small things that made the pages feel clunky are gone. No figure changes and nobody's access changes.

**Install over 3.9.17 or 3.9.16.** No database step of its own. Build and deploy the dashboard to every web server
(docs\BUILD-FROM-SOURCE.md), or apply the change bundle with Split-ChangeBundle.ps1 and build. A server still on
3.9.16 takes 3.9.17's database step first (`Install-CopilotAudit.ps1 -Dashboard` on the job server, with the nightly
task disabled), as that release's entry says; the bundle from 3.9.16 holds both releases. Then run
`tools\Test-CopilotUpgrade.ps1`, and open Admin > Health > Web servers to see every web server on 3.9.18. The site's
start-up file and its project file are not in this release. No script the nightly run calls changed.

### Added

- **Names open their details.** In more than sixty lists, a person's name opens their Person record, a manager's name
  opens the manager's, an agent opens Agent detail, an app opens App detail, a department opens Departments on that
  department, an agent's owner opens their agents, and an AI resource opens its page. The sign-in stays beside the name
  as plain text. A link is drawn only where you may open the page it leads to, so a list looks the same as before to
  someone who may not; privacy mode hides the same names it hid before. The CSV download holds the text, not the link.
  Lists that showed a raw sign-in for who changed, confirmed, exported or owns something now show the person's name
  where the directory has it.
- **Bars open their details too.** On nineteen charts a bar for an app, an agent, a department or a person opens that
  one's page.
- **Twenty more headline figures open the list they count**, each showing the same number: among them Unused and
  Fading on their own lists, the four reasons on Copilot on non-human accounts, the six counts on Agent checks, Swaps
  possible, People with an overlap, and Seats on the GitHub overview.
- **See also, at the foot of every report:** two to four other reports a reader most often opens next, each with one
  line on what it answers, above *Previous* and *Next*. Only reports in your own menu are listed.

### Changed

- **The search box says what it searches.** A list of people says *Search name, sign-in or department* as before; any
  other list (agents, sites, seats) says *Search this list*. The sort choice beside it is named for screen readers.
- **A filter chip keeps your search and your sort.** Choosing another segment, reason or view above a list no longer
  clears the search typed and the order chosen.
- **Every headline figure has its information icon.** A card whose only note was a short figure had none; it now has
  one, unless *How it is worked out* already explains the figure.
- **An empty list says *Nothing to list here*,** where it said *Nobody here* under a list of agents, sites or prices.
- **Directory changes says when there is no day to compare yet.** On the first day of kept history the page showed a
  period above an empty list; it now says history starts that day and each count says *no day to compare yet*. The
  dates it prints are the first day kept and the latest day compared where they differ from the period chosen.
- **Usage by license** labels its cards *Average hours used*; they showed hours under a label that said minutes.
- **Help text names a setting as Admin shows it** (Admin > Targets and assumptions, *Heavy user* and *Unused after*),
  not by its internal key, and no longer names a database table.

### Fixed

- **The figures on Directory changes opened the page without moving to the list:** their link named a part of the page
  that did not exist.
- **Some links to an agent, an app or an AI resource were drawn for people who could not open the page behind them.**
  They are now drawn only where the page opens.

### Known limits

- **A link is drawn by whether you may open the page, not by whether the person is in your part of the organization.**
  A manager or leader above your scope, or someone with no Copilot records, still shows as a link; their record then
  says there is nothing to show.
- **A person the directory has no display name for** now shows their sign-in in the Name column, on the page and in
  the CSV, where the cell was empty. The list still sorts and searches them as having no name.
- **Lists that recorded only a sign-in** (who changed, confirmed or exported something, a financial owner, the last
  maker of an agent) now show the name alone where the directory has it; the sign-in is on the person's record.
- **Some names are still plain text:** license names (there is no page for one license), policies and labels in a
  cell that lists several, an agent called by another where only its name was recorded, hand-typed owners on the
  onboarding tracker, and two agents or apps that share one name in a chart grouped by name.
- **Headline figures with no list of the same number stay unlinked**, among them the Pool's counts, License changes'
  assigned and removed, Heavy users on Demand, and most figures on the agent and security summaries.
- **A filter chip keeps the search and the sort through the page's script.** With scripts turned off it drops them, as
  before.
- **Not in this release, from the same review of the pages:** help on each column heading, splitting the three longest
  pages into a report and a register, and new names for the vaguer menu entries. Old addresses of merged pages are
  unchanged.
- **Checked on the demo database only** (2,317 people). The lists gained a key column each and no new query; none was
  timed at 160 million interactions.
## [3.9.17] - 2026-12-13

One definition for each word the pages count by, which release each web server is running, a helper that upgrades the
web servers one at a time, and the first pages that read the directory's history.

**Install over 3.9.16:** the database gains a table, a view, a function, an index and a setting, so disable the nightly task, run
`Install-CopilotAudit.ps1 -Dashboard` on the job server first, then build and deploy the dashboard
(docs\BUILD-FROM-SOURCE.md), or apply the change bundle from 3.9.16 with Split-ChangeBundle.ps1, run the installer and
build. Then run `tools\Test-CopilotUpgrade.ps1`, and open Admin > Health > Web servers to see every web server on
3.9.17. Nobody's access changes, and no role or scheduled task does (the site's own database account gains the right to write its row in the new table). The site's start-up file is not in this release. The job
server gains `tools\Deploy-CopilotWebFarm.ps1` and `tools\Export-DirectoryHistory.ps1`; no script the nightly run calls
changed. **Some figures move** with this release: *Changed* below names each page and the direction.

### Added

- **Which release each web server runs: Admin > Health > Web servers.** Each web server's site now reports itself to a
  new table, `dash.WebNode`, at most once a minute whenever it answers a page or the load balancer's probe: its machine
  name, its folder, its version and when it started. The tab lists them as Current, Other version or Not seen (no
  report for 10 minutes), and says so in one line when the servers that answered are on different versions.
  `tools\Test-CopilotUpgrade.ps1` checks the files on one server's disk; this shows what every server is running.
- **The probe gives the version.** `/healthz` answers `ok` as before, and now carries an `X-Insights-Version` header;
  `/healthz?v=1` answers `{"status":"ok","version":"3.9.17"}`. Still no sign-in, and no server or database name.
- **A helper that upgrades the web servers one at a time:** `tools\Deploy-CopilotWebFarm.ps1`, optional, run on the job
  server. It copies the built dashboard to each web server in the order given over WinRM (`Copy-Item -ToSession`; no
  CredSSP and no admin share), keeps each server's own configuration files, copies before it takes the site offline, backs up the site first,
  checks the server's `/healthz` for the expected version, and stops at the first server that fails after putting its
  backup back. It refuses a site folder that does not hold the dashboard and a build that is another release.
  `-CheckOnly` tests the ports and requirements without changing anything, and `-ShowRequirements` prints what
  WinRM needs and the commands that set it up. It never changes WinRM or a firewall itself.
- **Directory changes** (Licensing): who joined, left, was disabled or enabled again, or changed manager, department or
  job title in the period, from the history kept since 3.9.16, with whether each still holds a Copilot license. A
  person's page gains their **Directory history**. History starts on the first day kept and cannot be read back before
  it. No existing figure is re-counted "as of" a past day: a person is still counted by today's directory.
- **`dash.DirectoryAsOf(@day)`** and **`dash.DirectoryChange`** for reports built on the database, and
  `tools\Export-DirectoryHistory.ps1` (read-only): the directory as it was on a day, the changes between two days, one
  person's history, or the days kept, to the screen or a CSV file.
- **Heavy user: active days in the last 30** (`HeavyDays`, default 6), a setting on Admin > Targets and assumptions.

### Changed

Fourteen words had more than one test, depending on the page. Each now has one. docs\DASHBOARD.md lists them
(*Definitions*), and each figure's information icon states its rule, its days and the day it is taken at.

- **Not licensed** is no Copilot license held on the period's last day, from the license history. *Demand for
  licenses* moves to it and now counts the same people as *Rollout waves* (they differed by one or two). Adoption,
  Enablement and the license reports' unlicensed counts move with it: up or down by the few people whose license
  changed since the period's last day.
- **A person is counted** when their account is enabled in the directory today. The extra test "and found in the
  directory" is gone from Renewal sizing, Budget and renewal, Adoption, By license, the board pack, the people reports
  and the forecast: those counts stay the same or rise by the enabled accounts the directory load did not find. The
  take-back lists still include holders whose account is gone from the directory (the revoke list leaves out a
  disabled account, which has its own page), and say so.
- **Unused** is no use in the *unused after* days (`InactiveDays`, 28 as installed) up to the last day with data, with
  the license held at least that long. The revoke list used a fixed 30 days: it now follows the setting, so at 28 it
  lists the same people or a few more, and it no longer changes with the period chosen. Costs and savings and Suite fit
  count the same people; nobody is on both the revoke and the train list. GitHub Copilot seats and Foundry deployments
  are idle by the same days (they used their own 30): the same or a few more idle. The *Idle after* field is gone from Admin; its row
  stays in `dash.Setting`, unread. The 90-day grace for disabled accounts is unchanged.
- **Heavy user** is Copilot used on 6 or more (`HeavyDays`) of the last 30 days with data, whatever period the page
  shows. *Demand for licenses* scaled its own number with the period (5 days at 30, 16 at 90): its heavy-user figure is
  a little lower at 30 days and higher at longer periods, and is now the Upgrade list's people.
- **Shared agent** is any viewer or editor, person or group. The agent policy rule *shared, not in production* counted
  viewers only: it now also finds agents shared with editors alone (the same or more). `IsShared` is unchanged in the
  database.
- **Agent not used** is no interaction in the period by the people shown, autonomous agents left out. *Agent checks >
  In production, not used* tested the last use ever: for one team it can now list more. *My agents > Not used in the
  period* leaves autonomous agents out: the same or fewer.
- **Agent without an owner** is no owner set, an owner not in the directory, or an owner whose account is disabled;
  the owner is the workbook's, else the one set in reference data. The registry's *No owner* status and *Agent checks*
  now include all three (the same or more); the policy rule now reads an owner set in reference data (fewer false
  "no owner").
- **License cost** is whole calendar months at the monthly price: everyone who held the add-on on at least one day of
  a month, once. The month-by-month spend on Costs and savings charged by the day: its Copilot bars are the same or
  higher. They are the whole tenant's add-on, without people whose Copilot comes inside a suite, so they can still
  differ from a team's license cost on other pages. Budget and renewal's figure, at the contracts' own prices, is
  labeled **Contract cost**.
- **License price** is the one in Admin. *Prices that disagree* is now **Settings that disagree**, and also says when
  Copilot Seat Management's rate (`Seats.RatePerSeatMonth`) or its idle days (`Seats.InactiveDays`) differ from the
  settings here. A new Seat Management install starts at 28 idle days; **an existing one keeps the number it has**,
  and nothing it charges changed.
- **Seat** is Copilot Seat Management's word. License pool, Overlap and Swap say *licenses bought* and *licenses
  assigned*. Wording only.
- **Line of business** is Copilot Seat Management's funding owner and its tracking group. Chargeback says its groups
  are directory attributes, and the older reservation register says its entries are a leader's organization. Wording
  only: no charge changed.
- **Blocked** counts interactions: *Blocked interactions* on Security signals, Compliance, the board pack and Flagged
  interactions. Content signals counts the items and calls them *Blocked files*. The figures are the same.
- **"Today" for licenses** is the latest day of license data. *Non-human accounts* and *Departures ahead* read the
  period's last day: they change only when a period ending earlier is chosen.
- **Licenses reclaimed** on License action outcomes counts a person once however many exports named them: the same or
  lower.

### Fixed

- **Making a profile on Admin > Access profiles asked Active Directory after it had started writing**, once for each
  holder, when *Grants to groups only* was on. It now asks before anything is written, as Admin > Access does; saving a
  profile asks first too.

### Known limits

- **The web-farm helper's copy to a remote server was not run**: this PC has no second machine. Its checks, its
  parsing of the probe, what it keeps and which backups it removes are tested; the remote steps are tested only by
  reading them. Run it with `-CheckOnly` first, then on one server.
- **A web server is listed only after it answers a page or the probe**, and a server that stops is shown as Not seen
  after 10 minutes, not at once. Two servers that share a machine name and folder would show as one.
- **Directory changes starts on the day 3.9.16 was installed.** Earlier changes are not in it.
- **Copilot Seat Management keeps its own idle days and rate**, in its own database. They are compared and warned
  about, not overwritten.
- `HeavyDays` is set on the Admin page; the maintenance script's `SetDashboardSetting` does not take it.
- The agent policy rule *unused* keeps its own number of days counted from today, since it runs outside any period.
- **Two idle figures still rest on 30 days because their source does:** a premium Power Platform license (Microsoft's
  activity export gives active days in 30) and a Foundry *account* on Costs and savings (its request totals are kept
  for 30 days). Foundry *deployments* follow the setting.
- **Unused has two tests on the same days, on purpose:** *Unused licenses* and *License optimization* count no Copilot
  use at all; the revoke list, Costs and savings and Suite fit count no use that needs the license.
- On a phone-width screen, one long site address on Sensitive content's chart reaches 2 pixels past the chart's edge
  (found by the layout audit; every other page at every width is clean).
- The web-farm helper keeps each server's own `appsettings.json` and `web.config`. A release whose notes say either
  changed is installed with the installer on each server.
## [3.9.16] - 2026-12-12

The directory's changes are kept from now on, views inside a report are found by search, a script checks an upgrade,
and the agent tables say "shared" one way.

**Install over 3.9.15:** the database gains two tables and a column, so disable the nightly task, run
`Install-CopilotAudit.ps1 -Dashboard` on the job server first, then build and deploy the dashboard
(docs\BUILD-FROM-SOURCE.md), or apply the change bundle from 3.9.3 with Split-ChangeBundle.ps1, run the installer and
build. Then run `tools\Test-CopilotUpgrade.ps1` to confirm it all landed. No grant, role or setting changes, and no
scheduled task changes. The job server gains `tools\Test-CopilotUpgrade.ps1` and `tools\upgrade-check.psd1`; no script
the nightly run calls changed. A server on any release from 3.9.3 installs it the same way.

### Added

- **The directory as it was.** Until now each night's load replaced the org chart and account status, and only today's
  were kept. The dashboard refresh now compares the directory with what it last saw and keeps every change in two new
  tables: `dash.PersonHistory` (a row for each stretch of days over which a person's manager, department, title,
  account status and the rest stayed the same, and a row from the day someone is gone) and `dash.DirectoryDay` (each
  day's count of people added, changed and left). It starts with the first refresh after the upgrade. **No report reads
  it yet:** every page shows today's organization, as before.
- **Find a report finds the views inside a page.** Typing *not shared* lists **Agent inventory › Agents not shared**;
  the same for the other views of Agent inventory, Agent registry, Agent sharing by month, Foundry deployments, GitHub
  Copilot seats and Upgrade, train or revoke. A view is listed under its report and opens the report set to it. The
  words can be typed in any order.
- **What's new** on the start page: a line that opens the latest additions to the reports the viewer can open, each
  with a link. It never lists a report the viewer cannot open.
- **A check to run after each upgrade:** `tools\Test-CopilotUpgrade.ps1`. Read-only. It confirms the release's files are
  in the source folder, its tables, views, columns and procedures are in the Copilot database, and the built dashboard
  is this release's; each line says OK or MISSING and it exits 1 when one is missing. The upgrade guide runs it.
- **`IsSharedWithAnyone`** on `dash.AgentInventory` and the view `dash.Agent`: shared as the dashboard's pages mean it.
  1 when at least one person or group can view or edit the agent, 0 when nobody can, NULL when the workbook leaves the
  sharing out. docs\SCHEMA.md and docs\REPORTING-REFERENCE.md set the two columns side by side.

### Changed

- **`IsShared` is unchanged**, in its values and its meaning (viewers only; 0 where not recorded). A report built on it
  gives the figures it gave before. The two columns differ only for agents shared with editors and no viewers, and
  agents whose sharing is not recorded.
- Find a report counts *matches*, since a match may now be a view.

### Fixed

- **A save on Admin > Access asked Active Directory inside the open change**, up to six times, when *Grants to groups
  only* was on: a slow or unreachable domain controller held the access tables locked for as long as it took. It now
  asks once, when the save begins and before anything is written. With the rule off, as installed, AD was never asked
  and is not now.

### Measured, not changed

- **Content signals at full size.** Security > Content signals timed on the stress database (160.6 million
  interactions, 279.5 million resources read, two years, 8 cores): its three queries together took 0.3 to 0.9 s for
  30 and 90 days and 2.7 to 2.9 s for 365 days across the whole company; 0.3 to 1.1 s for a team of 37,231; 0.1 to
  0.4 s for a team of 584. First and repeat runs were alike. Nothing was optimized: it is inside the bar the other
  pages are held to.
- **Directory history at 210,000 people:** 5.5 s for the first run (the baseline), 1.4 s on a night with no change,
  1.6 s on a night with 2,000 changes, 500 leavers and 300 joiners; 98 MB for the baseline.

### Known limits

- **The directory history has no page and no report yet,** and starts on the day of the upgrade: nothing earlier can be
  brought back. A change is dated the day the refresh first saw it, in the reporting time zone; after nights with no
  refresh, the change happened somewhere in the gap (`dash.DirectoryDay` has no row for those days).
- A directory load that comes in short but inside the delete guard (a domain not read, say) is kept as it was seen:
  the missing people show as gone that day and as added when they are back.
- It keeps what `audit.UserDirectory` holds for each sign-in name. Someone whose sign-in name changes shows as one
  person leaving and another joining. The management chain above the direct manager is not kept: it follows from each
  manager's own rows.
- Find a report finds the views listed in `NavViews.cs`: the named views of six pages. A filter typed into a page (a
  department, an owner) is not a view and is not found.
- What's new is a list written at each release, not built from the changelog.
- The four views of Agent sharing by month open the page's "nothing to compare yet" note until two months are kept.
- With *Grants to groups only* on, every Access save for a DOMAIN\name asks AD once, also one that only removes or
  narrows (before, only a save that gave something new did). The Profiles tab still asks AD for each holder while it
  saves; it was not changed.
- On Copilot Seat Management pages the menu still lists a view an administrator turned off in Reports shown; the view
  itself stays off and opens the whole list.
- The upgrade check was run on this PC against a built dashboard and a test database, not on the client's servers, and
  not against a site installed in IIS. It reads the dashboard's dll for a text; it does not open the site.
- Content signals was timed as SQL on the stress database, with the hints the dashboard adds, not through the page in
  a browser at that size, and on 8 cores at MAXDOP 8 rather than the 6 the client's server uses.
- The single AD lookup was tested with the rule on against a stand-in for AD; no domain controller was made slow.

## [3.9.15] - 2026-12-12

Agents ranked by use, shared and not shared, and each month's sharing kept so its effect can be measured; a weekly
email cut to its figures; and the two ways to show the whole company named so they cannot be taken for each other.

**Install over 3.9.14:** the database gains one table, so run `Install-CopilotAudit.ps1 -Dashboard` on the job server
first, then build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md), or apply the change bundle from 3.9.3 with
Split-ChangeBundle.ps1, run the installer and build. No grant, role or setting changes. `tools\Import-AgentWorkbook.ps1`
and `tools\Send-CopilotWeeklyReport.ps1` changed: the job server takes both; its scheduled tasks stay as they are.

### Added

- **Agents not shared**, a view of Agent inventory: the agents shared with nobody, the most used first. Every view of
  the inventory now opens by most interactions. *Shared agents* lists how many people and groups can view and edit each.
- **Onboarded agents by use.** Agent registry lists each agent's interactions (of the copy that counts, and of all its
  copies together) and its sharing; *Onboarded agents, most used first* ranks those on the tracker.
- **Agent sharing by month** (Agents): who each agent was shared with in one month against another, what changed, and
  its interactions in each, with a CSV and every month kept. The nightly load of the agent workbook keeps the month
  under way in the new table `dash.AgentSharingMonth`, and leaves a month that has ended as it was.
- Help: *Shared, not shared, and what sharing changed* (docs\DASHBOARD.md) and *Two ways to show the whole company*
  (docs\OPERATIONS.md).

### Changed

- **The weekly Copilot email is short:** the week, the table, one line under it, the two charts and a
  line pointing to the workbook. The box of warnings, the table of definitions and the notes are gone from it; how each
  figure is counted is on the workbook's *Notes* sheet. The late-data warning is one short sentence.
- **The weekly email has no amounts of money.** The money saved and found stays on the start page and on Costs and
  savings, and the AI bill on Daily brief and AI spend across Azure. The setting `WeeklyReportSavings` does nothing now.
- **People in Active Users and not in Users Enabled** are no longer in the email, which said they *used Copilot without
  being in the group*. The workbook's *Notes* sheet counts those *not found among the members* of the group: a large
  number usually means sign-in names that differ between the audit log and AD, not licenses lost.
- **Company-wide access (all sections)** is the new name of the role *Organization*, and **Whole company, these sections
  only** of a grant's *Whole organization*. Only the words changed: the role is stored as `Organization`, as before, and
  Power BI's role keeps its name. Each has an information icon saying what it widens.
- **A page refused for lack of company-wide access names the narrower grant that opens it:** its section for the whole
  company. It said *organization-level access*, which read as the role that widens every section.
- **Shared** counts an agent's editors as well as its viewers, on Agent inventory, Agents in use and Agent registry, and
  says *Not recorded* where the workbook leaves the counts out. It counted viewers alone, and showed *No* for both.

### Fixed

Found by an adversarial review of this release; the first three are older than it:

- **The data API's license pool** (`/api/v1/license-pool`) gave the tenant's seats to anyone with the Licensing section,
  for their own team too. It now needs what its page needs: the section for the whole company, with no team chosen.
- **A page listed in two sections** (AI apps beyond Copilot, AI resource detail) could be refused to someone who holds
  one of them for the whole company and the other for their own team. It opens through the one that shows it.
- **A refusal no longer offers a request link to a profile that would not open the page**, one that gives its section
  for a team alone with no role that shows the whole company.
- **Ad hoc reporting widens every section its holder has**, as Company-wide access does. It always did; the page now
  says so beside its box, and *Check access* and the start page name it as the reason.
- The start page says which sections a grant shows someone for the whole company, where it said they saw no data.

### Known limits

- Whether the agent workbook counts an agent's owner among its editors, it does not say. If yours does, few agents are
  *not shared*; that view says how many agents have no viewer and one editor.
- No month before the upgrade can be brought back: the first one kept is the month 3.9.15 is installed in.
- The workbook counts the people and groups an agent is shared with, not how many people a group holds, and does not
  say when an agent is open to everyone in the organization: such an agent can be under *Agents not shared* and be used
  by many.
- `dash.AgentInventory.IsShared`, `dash.Agent` and the agent policy for shared agents with no certification still count
  viewers only, since other reports read them.
- The weekly report's workbook was not built in testing: the Excel module it needs is not on the test machine.

## [3.9.14] - 2026-12-11

Success stories are no longer offered to anyone, and how *Grants to groups only* (3.9.13) works is said plainly:
installing 3.9.13 or 3.9.14 changes no one's access, and people can still be granted access one by one until you
choose otherwise.

**Install over 3.9.13:** nothing in the database changes, and no SQL script needs running. Build and deploy the
dashboard (docs\BUILD-FROM-SOURCE.md), or apply the change bundle from 3.9.3 with Split-ChangeBundle.ps1 and build.
`tools\Send-CopilotWeeklyReport.ps1` changed: the job server takes it from the bundle; its scheduled task stays as it is.

### Changed

- **Success stories are no longer offered.** The menu has no *Success stories*; its address goes to Start, for a
  visit and for any change. The Stories role is no longer offered in Admin › Access (someone who holds it still sees
  it there, so it can be unticked). Admin › Email no longer shows *Success stories quoted* or *Remind the curators
  at*, and keeps what was saved. The weekly Copilot report quotes no story, has no *Stories* sheet and sends no
  curators' reminder. The stories entered so far stay in `dash.SuccessStory`, untouched. Nor can the role be added
  to an access profile, offered from today's grants, or granted with `Invoke-CopilotMaintenance.ps1 -Task GrantRole`
  (`-Task RevokeRole -Role Stories` still takes it away), and the morning pre-cache no longer reads the stories. Help no longer describes them to anyone who does not
  administer: the dashboard guide's *Beta reports* article is about beta reports only, and the administrators' guides
  say success stories are no longer offered.

### Grants to groups only, made clear (3.9.13, unchanged)

- **Off after installing.** Admin › Access › Rules › *Grants to groups only* starts at *Allowed*: after installing
  3.9.13 or 3.9.14, Access and Profiles grant sections, roles and profiles to single people exactly as before.
- **Moving to groups at your own pace.** Keep granting people one by one for as long as you need, move them into AD
  or Entra groups as you can (the panel counts the people who hold a grant of their own), and choose *Refused: groups
  only* when they are all moved.
- **Turning it on removes no one's access.** What people hold stays and can still be narrowed or removed; only a new
  or wider grant to a single person is refused. Choosing *Allowed* again takes effect at once.
  `Invoke-CopilotMaintenance.ps1 -Task GrantRole` still grants to a person, for a break-glass account.

### Fixed

Found by an adversarial review of 3.9.13:

- **Only a full administrator turns *Grants to groups only* on or off.** An administrator limited to the Access page
  could turn it off, grant someone, and turn it on again. They now see the setting but cannot change it.
- **Widening a profile held by a name AD does not confirm is a group is refused** while groups only is on. Before
  3.9.13 a `DOMAIN\name` could be marked Group without a check; it was not counted as a person, so its profile could
  be widened.
- **Content signals' *Injected resources* and *Blocked resources* no longer open Flagged interactions.** They count
  resources, and Flagged interactions lists interactions, so the numbers differed. Their notes say where the
  interactions are counted.
- docs\OPERATIONS.md says what `dash.vGovernedGrant` leaves out (administrators from the settings or an Entra app
  role, and people the level rule lets in without a grant), that `GrantId` repeats (key a row by source, id and
  role), and that `Note` is an administrator's free text.

### Known limits

- Success stories are hidden by a switch in the code (`SuccessStories.Offered` in the dashboard and
  `$script:StoriesOffered` in the weekly report), not by a setting: offering them again takes a release.
- From the same review, not changed in 3.9.14: with groups only on, each `DOMAIN\name` is looked up in AD while
  the save holds its database transaction, one lookup a name, so a slow domain controller slows that save (and, on a
  server off Windows, every `DOMAIN\name` is refused as not a group). Content signals reads the fact tables for the
  period on each visit, which may be slow over long periods. A profile that gives an older per-report Preview cannot
  be saved while a person holds it with groups only on. A real AD group recorded as a person (by
  `-Task GrantRole` when AD could not be asked) cannot be widened or retyped there while groups only is on.

## [3.9.13] - 2026-12-11

Every security signal the loaded Purview records carry, each on its own, and access that an identity governance tool
can govern. Two pages join Security signals: *Content signals* (labeled answers, web searches made with labeled
content in hand, and the types and sites of injected and blocked content) and *Agent signals* (agent sign-in changes,
shares, publishing, administrators' unblocks and tenant setting changes, agents changed by guests or disabled
accounts, and security signals by agent). Security signals gains deferred data loss checks and answers by model
provider. A new rule grants access to groups only, and two read-only views list every grant for a tool such as Oracle
Identity Governance to reconcile and review. Nothing new is loaded.

**Install over 3.9.12:** run `Install-CopilotAudit.ps1 -Dashboard` on the job server (two new views and a role in the
dashboard database; nothing is taken away). Then build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md), or apply
the change bundle from 3.9.3 with Split-ChangeBundle.ps1 and build. The Workbench worker does not need to be rebuilt.

### Added

- **Content signals** (`/security/content`): labeled answers by label, web searches with labeled content over time,
  injected content by type and by site, and blocked content by type. The injected and blocked figures open Flagged
  interactions. Personal OneDrive sites are grouped without the Compliance role or in privacy mode.
- **Agent signals** (`/security/agents`): figures and a trend for agent sign-in changes, shares, publishing,
  unblocks and deployments, blocks and tenant agent setting changes; agents changed by guests or disabled accounts;
  security signals by agent; and a list of the changes to review. Who made each change shows only to the Security
  role, for the whole organization, with privacy mode off.
- **Grants to groups only** (Admin › Access › Rules, setting `GroupGrantsOnly`, off by default). On, Access and
  Profiles refuse a new grant to a single person and refuse to widen one a person holds, so access is given through
  AD or Entra groups that an identity governance tool requests, approves, reviews and removes. What people hold is
  kept and can be narrowed or removed; a profile a person holds directly can be narrowed, not widened. A DOMAIN\name
  marked Group must be a group in AD, or the grant is refused. `Invoke-CopilotMaintenance.ps1 -Task GrantRole` still
  grants to a person, for a break-glass account.
- **What a governance tool reads.** `dash.vGovernedGrant` lists every role each person or group holds, given directly
  or through an access profile, with its sections, scope and who granted it when; `dash.vGovernedProfile` lists each
  profile with its owner, approver, longest grant and holders. Role `CopilotGovernanceReader` reads these two views
  and nothing else. docs\OPERATIONS.md says how to add a tool's account to it.

### Changed

- **Security signals** shows interactions whose data loss check was deferred and the answers by model provider,
  apart from the three signals' totals. Its coverage panel and docs\SECURITY-COVERAGE.md list the new signals.

### Known limits

- Content signals reads bi.FactInteraction and bi.FactAccessedResource for the period, which may be slow over long
  periods on large tenants.
- *Disabled* on Agent signals is the account's state now. A sign-in change record says a change was made, not what
  it was.
- The Governance Workbench's schema baseline was carried over from 3.9.12 with its release line changed: nothing in
  the Workbench changed, and its baseline can only be taken with Windows sign-in.

## [3.9.12] - 2026-12-10

From a list to the person. A name on Ad hoc reporting's User usage opens that person's Person record for the list's
dates, and the investigation lists and Copilot Seat Management's people lists do the same for their period, for
whoever may open Person record. Seat Management's people lists show since when each person has held their seat. User
usage now says that its Copilot Chat and premium interactions overlap, so they need not add up to Interactions.

**Install over 3.9.11:** nothing in the database changes, and no SQL script needs running. Build and deploy the
dashboard (docs\BUILD-FROM-SOURCE.md), or apply the change bundle from 3.9.3 with Split-ChangeBundle.ps1 and build.

### Changed

- **User usage says its Copilot Chat and premium interactions overlap.** On Ad hoc reporting's User usage and My
  people's usage, the two are not parts of Interactions and need not add up to it: Copilot Chat in work mode with a
  license counts in both, and Copilot Studio agents or Copilot in the apps on days without a license in neither. The
  list's help and the Interactions card now say so; the figures and the CSV's columns are unchanged.

### Added

- **From a list to the person.** A name on Ad hoc reporting's User usage opens that person's Person record for the
  list's dates (every record, today's too, where none were given), so the record's figures are the row's. The lists kept for
  investigations do the same for their period: Compliance's Access to labeled content, Security's Flagged
  interactions and an agent's People who used it. In Copilot Seat Management, a line of business's People in the
  tracking group and its Copilot Studio people lists open it over the weeks chosen, for someone AI Insights knows.
  The link shows only to someone who may open Person record (the Compliance or Ad hoc reporting role, the page not
  turned off or in beta for them); others see the name as before, and the CSV keeps it as text. Person record now follows dates in its address, as Person details already did.
  Licensing, enablement and forecasting lists were left as they are: their readers seldom hold those roles, and
  their rows are about licenses rather than a person's use.

- **Licensed since on Copilot Seat Management's people lists.** A line of business's People in the tracking group,
  and Seats no LOB claims, show since when each person has held their seat, sort by it and put it in the CSV. It is
  the date the reclaim rule already goes by: the earlier of the day the seat read first saw the seat and the date of
  its license state in Microsoft 365. A seat held from before the Workbench's first seat read shows that read's day
  (or an earlier license state date), not the day it was first assigned; blank where a seat was read before the
  Workbench kept that day and Microsoft 365 gives no date. No schema change.

### Known limits

- **The seat pages were not opened on a running site.** The local demo would not open Copilot seats for the test
  identity; the new Licensed since query was run against the local Workbench database instead (every one of 1,915
  seat holders got a date), and the page markup is checked by tests. The Person record links on User usage,
  Flagged interactions and an agent's People who used it were followed on a running site, with and without the role.
- **Licensed since is the Workbench's own date.** A seat held from before the first seat read shows that read's day
  (or an earlier license state date in Microsoft 365), not the day it was first assigned. AI Insights keeps its own
  Licensed since from the license history, which is not used here.
- **Not tested** against the client's data, IIS or Kerberos.

## [3.9.11] - 2026-12-10

Each line of business sees its own. A line's seat admins, business owner, delegated approvers and finance partner
now open the seat reports, with only the rows about their line; FinOps, auditors, AI Insights administrators and the
Platform Owner see every line. Hierarchy audit, Hierarchy mapping, Seat management roles and Sync and freshness are
the Platform Owner's alone. A line's business owner is changed by that owner or the Platform Owner. The menu is in
parts, each A to Z. The Agent registry lists fewer agents that are not on the tracker: only those in a production
environment, shared with at least 5 people, or shared with a group.

**Install over 3.9.3 to 3.9.10** (the change bundle runs from v3.9.3, so it serves all of them):
1. No database change, on either database. If you are coming from 3.9.9 or earlier, run the steps 3.9.10 lists first.
2. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md). No project file and no
   `Program.cs` change. The Workbench worker does not need to be rebuilt.
3. On **Admin › Agent tracker › Rules**, check *Production environments*: it must name each environment onboarded
   agents end in, in full. The Agent registry now says when it is empty, or when a name matches no agent's environment.

### Changed
- **Seat reports by line of business.** Before, the seat reports opened to the central roles only, and no setting
  could narrow them to one line. Now a seat role on a line of business (seat admin, business owner or shared-service
  owner, delegated approver, finance partner) opens:
  - **Exception report** and **Detailed audit**: the people in the line's tracking group who should not be, and the
    people in another line's group whose correct group is theirs (marked *May belong in your line of business*).
  - **New hire report**: the line's new hires, and new hires elsewhere who report up to the line's expected leader
    (marked *Reports up to your line of business's leader*).
  - **Duplicate review**: the people in two or more tracking groups where one is the line's.
  - **Reservation summary**: the line's months and weeks, without the reconciliation, the *No LOB* and central-cost
    rows, or Certify and Reopen.
  - **Lines of business**: their lines only (in both Workbench modes; central roles and administrators see all).
  The same holds in the emails of these reports, which are built as the person sees the page.
- **The Platform Owner's alone**, with Copilot seats only: **Hierarchy audit** and **Hierarchy mapping** (in both
  modes), **Seat management roles** and **Sync and freshness**, refused at their address and on every change too.
  While nobody holds the Platform Owner role, an AI Insights administrator still opens Seat management roles to name
  the first. FinOps and auditors keep every line in the other reports.
- **Changing a line's business owner**: the owner hands over to the person taking over, or the Platform Owner changes
  or clears it. FinOps no longer changes it, and only the Platform Owner leaves a line with no owner, on the line's
  page and on its Edit form. Seat admins are added and ended as before (the line's seat admins, its owner or the
  Platform Owner).
- **The menu in parts, each A to Z**: the report sections, then Ad hoc reporting, then Agent onboarding, then Copilot
  Seat Management, then Admin, with a line between parts. Each section's pages, and Admin's entries and their links,
  are listed by name.
- **Agent registry: which agents not on the tracker it lists.** Before, any agent shared with anyone (one person or
  one group) was listed, which filled the registry with personal and development agents. Now one is listed when it is
  in a production environment, or shared by name with at least the people set on Admin › Agent tracker (*People an
  agent not on the tracker is shared with before it is listed*, 5), or shared with a group. A share with a group counts
  as enough people whatever the group's size, since the agent workbook says how many groups an agent is shared with,
  not how many people they hold; set *A share with a group counts as enough people* to No to count people by name
  only. The headline notes say which agents are listed.
- **Agent registry: a note on the production environments** when the rule is empty (the workbook's in-production flag
  then decides) or names an environment no agent is in.

### Known limits
- A line of business's seat admin sees a new hire elsewhere only when Hierarchy mapping names the line's expected
  leader and that leader is in the new hire's manager chain.
- Duplicate review of a month certified before 3.9.11 kept no line of business for each person: there a line's own
  viewers get the people whose group list names the line, which misses a person only if the line was renamed since.
- How many agents the new registry rule lists depends on the client's sharing: not measured on the client's data
  here. An agent shared with a group is listed whatever the group's size (the inventory does not say); where that
  keeps too many, set *A share with a group counts as enough people* to No. A read-only query for SSMS that counts them under each rule is in the PR.
- Not tested against the client's directory or groups; tested on the demo data and the test suites.

## [3.9.10] - 2026-12-09

Copilot seats week by week, and who is using their seat. Each line of business's seats are counted Saturday to Friday,
the weeks of the weekly Copilot report, against the same reservation as the months, and certified each week from the
following Monday by the line's own seat admin or business owner. A line of business's people list adds Low use, and
each person's Copilot interactions and active days, over the weeks picked above it. The months are unchanged.

**Install over 3.9.3 to 3.9.9** (the change bundle runs from v3.9.3, so it serves all of them):
1. On the Workbench database, in SSMS, run `governance\src\Governance.Database\Scripts\070-seats.sql` and then
   `900-grants.sql`, from the split bundle. They add the table `core.SeatWeek`, the setting
   Seats.LowUseInteractions (10) and the grant that lets the Platform Owner reopen a week; nothing else changes.
   The AI Insights database does not change: if you are coming from 3.9.7 or earlier, run
   `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once as 3.9.9 says.
2. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md). No project file and no
   `Program.cs` change. The Workbench worker does not need to be rebuilt.

### Added
- **Weekly reservation** (Copilot Seat Management, and Ownership registry with the whole Workbench;
  `/workbench/Registry/Seats/Weekly`). Each line of business over a Saturday-to-Friday week: reserved, peak, low,
  average and week-end seats, charged seats (the larger of the peak and the reservation), the weekly charge and the
  overage, at the weekly rate (Seats.RatePerSeatMonth times 12, over 52), and the days measured. Pick a week; the
  last one ended shows first. Export CSV, and *Email me this report*.
- **Certified each week.** From the Monday after the week, a line of business's seat admin or business owner
  certifies its line, on this page or in the new *Weekly reservation* panel of the line's seats page (its last six
  weeks); the Platform Owner certifies any line, or every line at once. With days missing a reason is asked for. A
  certified line is frozen (`core.SeatWeek`) and never changes; only the Platform Owner reopens it, with a reason.
  Both are in the audit trail. Everyone who opens Copilot seats opens the page, seeing the lines they see there.
- **Low use**, a tab after Inactive on a line of business's *People in the tracking group*: a seat with some Copilot
  use but fewer interactions than **Seats.LowUseInteractions** (10, on Seat groups' settings) in the weeks picked.
- **Weeks of use** above the list: the last 4, 13 or 26 whole weeks (13 at first) decide Inactive and Low use there.
- **Interactions and Active days** for each person in the weeks, from AI Insights' weekly records: columns of the
  list, sortable, and in its CSV with the period. They are read for the whole tracking group in one query (5,000
  people in about a quarter of a second on the test data). A seat holder AI Insights has no record of shows *Not in
  AI Insights*, is counted in a note, and is never under Low use. The line's seat admins and business owners see it,
  as they see the page.

### Changed
- **Inactive on a line of business's people list** goes by the weeks picked: no interaction in AI Insights and no
  activity in the usage report in those weeks. Copilot seats' own figures still use Seats.InactiveDays.

### Fixed
- **Seat groups said "Not read yet" of a Microsoft group for reporting that the night had read.** Such a group is read
  by the job server (tools\Import-MicrosoftGroups.ps1), not by the seat read. *Last read* now shows its members, its
  kind and when the job server read it (by its Entra object ID, else by name), "Last members kept" where the delete
  guard kept them, and "Not read yet" with who reads it until the first read.
- **The Whose use row on User usage and Agent usage, and the time range on My people's usage and agents, did not line
  up.** Every box has its information icon beside its label, all boxes are one height, and the "or" sits between.
- **Help showed some guides' Markdown as text**: tables with `|--:|` dividers, bold or italic running onto the next
  line of a list item, a code block in a quote. All three render; a test checks no article shows a mark.

### Known limits
- A reservation changed after a week was certified does not adjust that week (months get an adjustment; weeks do not).
- A week's figures come from the same daily seat read as the months: a day not read is missing from the week too.
- Tested on the local demo databases only, not on the client's servers, IIS or real seat and usage data. The Workbench
  demo's people are not in the AI Insights demo, so the use columns were checked with the query itself against AI
  Insights' data, not on the page with real people. Certify and Reopen were tested end to end in the integration
  tests; on the site only the refusal for a week not yet over was tried, so nothing was saved there.

## [3.9.9] - 2026-12-09

People find their way, and help themselves. The list of reports is in order by name; Admin moves out of it to a gear
at the top right; a question mark beside the gear opens Help, which shows the product's own guides as articles, each
to the people it is for, with a search and what the page on screen is for; and with Entra sign-in, Sign out ends on a
page of its own and the next sign-in asks for the account again. Nobody's access to a report or to data changes.

3.9.8 was merged without being published as a release. This release carries it: everything under 3.9.8 below is in
3.9.9.

**Install over 3.9.3, 3.9.4, 3.9.5, 3.9.6 or 3.9.7** (the change bundle runs from v3.9.3, so it serves all five):
1. On the job server, where the bundle is split, run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard`
   once (with `-Database`, `-LicenseDatabase`, `-ActivityDatabase` and `-TrustServerCertificate` as before). 3.9.9
   itself changes nothing in the database; the run is for what 3.9.8 and the releases before it added (see 3.9.8).
2. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md). **Split the full bundle, the one
   with the Markdown guides, before building:** Help is built from `docs\` and `RUNBOOK.md` as they are on the build
   server, so guides left at an older release give an older Help. No project file changes: the guides are built in
   by a new file, `dashboard\CopilotInsights\Directory.Build.targets`, so a `CopilotInsights.csproj` edited for a
   package feed of your own stays as it is. `Program.cs` does change. The Workbench's database and worker are not
   touched.

### Added
- **Help, on every page.** The **?** at the top right opens a panel that says what the page you are on is for, what
  it helps with and what to do, with a box to search Help and a link to every article. *More about this report* (on an
  Admin page, *More about this page*) opens what the guides say of it: what it answers, what it is counted by, whether
  it names people, and the articles that speak of it. The panel works without script.
- **The articles are the guides.** Help (`/help`) shows every guide in `docs\` and the runbook as articles, one for
  each heading: 20 guides, about 580 articles. They are built into the dashboard when it is built, from the same
  files, so there is no second copy to keep in step: change a guide, build, and Help has it. A dashboard built
  without the guides beside its source still works, and its Help says it has no articles.
- **An everyday guide, `docs\HOW-TO.md`.** Tasks, one at a time: find a report, change the period, look at one team,
  sort and search a list, download a list as CSV, print, get a report by email and change or stop it, share a view,
  see how a figure is worked out, read a chart, why a group is combined, ask for access, the keyboard, sign out.
- **Each article is for someone, and nobody else is shown it.** Everyone the dashboard lets in reads the everyday
  guide and the general parts of the dashboard's guide. A section's reports are an article for the people with that
  section, listing only the reports in their own menu: one that needs a role they lack, is turned off, or is a
  preview they were not given is not described. The seat management guide is for people with Copilot Seat
  Management; the guide to the Purview signals covered, for people with Security. The operations guide and the Admin
  pages are for anyone with an Admin page. Installing, Entra sign-in, the pipeline, the scripts, the schema and the
  reporting guides are for full administrators, and so is any guide added later without saying who reads it. An
  article that is not open to a person is not in their list, not found by their search, not linked from the articles
  they read, and its address answers as one that does not exist. Someone the dashboard does not let in has no Help.
- **Search.** A few words are enough; the small words of a question are left out. Articles with every word come
  first, a word in a title counting most and the everyday guide ahead of the others. The reports in the person's own
  menu whose name or description matches are listed too.
- **With Entra sign-in, a sign-out that holds.** Sign out ends on `/signed-out`, a page that needs no sign-in and
  shows nothing of the dashboard, with *Sign in again*. The next sign-in from that browser asks Entra ID for the
  account again (`prompt=login`), so the browser's or the device's own Microsoft session no longer signs the person
  straight back in. Someone signed in whom the dashboard does not let in can sign out too.

### Changed
- **The report sections are in order by name.** A to Z, then Copilot Seat Management (with the whole Workbench, its
  sections in their own order), with a line between the two parts. The start page's cards follow the same order. Only
  the order changed: every section and report a person had is there, none is added, and a report listed in two
  sections is reached through the same one as before.
- **Admin is a gear at the top right.** For anyone with an Admin page, the gear opens the Admin entries, each with
  its one-line description, and *Data sources*, which was in the list under Start. Admin is no longer a section of
  the list; while a report is being looked for in *Find a report*, the Admin entries that match still show, last. Every
  Admin page keeps its address and its rule. The gear and the question mark close on Escape, on a click elsewhere, and
  when the other opens; both work without script.
- **On a phone, the button that opens the list** names the section a report is reached through, never Admin.

### Known limits
- **With Windows sign-in there is still no Sign out.** The browser sends the Windows account again on the next
  request, so nothing the dashboard does would sign anyone out; the everyday guide says to lock the computer.
- **The Entra sign-out was not run against a real tenant.** Tried on a local site with made-up app values: the
  signed-out page showed without a sign-in and without the menu, a first visit was sent to Entra ID without
  `prompt=login`, and a visit after a sign-out with it. The whole trip through Entra ID and back, and the mark being
  cleared once a sign-in succeeds, are covered by reading the code and by tests, not by a sign-in.
- **Anyone with an Admin page reads the whole operations guide**, including the parts about Admin pages their role
  does not cover. They can read how those pages work; they still cannot open them.
- **Help is as new as the guides on the build server.** A build from the bundle without Markdown leaves the guides,
  and so Help, at the release last split in full.
- Help's search is of words, not of meaning: *export* finds the article on downloading a list because the article
  says export. A word the guides do not use finds nothing.
- Not run on IIS, behind a load balancer or on the client's data. Tried on a local site on a demo database: as a
  full administrator, as someone with Leadership only, as someone with one Admin page and as someone the directory
  does not know, each saw their own articles and was answered "no such article" at the address of any other; the
  panel, a search, an article and a section's reports were looked at on a desktop and at a phone's width. Under a
  virtual directory, on a Release build, every address on Help's pages carried the base and every article Help lists
  opened.

## [3.9.8] - 2026-12-08

Security signals covers every Purview AI signal the loaded data supports, and says which it does not. Blocked
resources are counted by the policy that blocked them; each flagged interaction shows that policy and the most
sensitive label on what Copilot read, and can be filtered by either; web searches are a figure and a series of their
own, apart from the signals; and a panel lists each Purview AI signal, where it is in the dashboard, and what the
ones not covered would take. Nothing new is loaded: no record type, data source or Graph permission is added.

**Install over 3.9.3, 3.9.4, 3.9.5, 3.9.6 or 3.9.7** (the change bundle runs from v3.9.3, so it serves all five):
1. On the job server, where the bundle is split, run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard`
   once (with `-Database`, `-LicenseDatabase`, `-ActivityDatabase` and `-TrustServerCertificate` as before). From
   3.9.7 it adds one table, `dash.FlaggedItem`, and changes one stored procedure, `dash.usp_RefreshDashboard`; no
   column or setting. From 3.9.6 it also changes `dash.usp_ConvertOlderRoles` (3.9.7); from 3.9.3 to 3.9.5 it also adds
   3.9.6's seven tracker tables and nine settings.
2. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md). The Workbench's database and
   worker are not touched.
3. The next refresh (the night's, or `Invoke-CopilotMaintenance.ps1 -Task RefreshDashboard`) fills the new table
   for every day the flagged interactions cover; until then the blocked resources show *Policy not recorded* and
   no label.

### Changed
- **Blocked resources by policy.** A new panel on *Security signals* counts the interactions a Purview policy blocked
  content in, under each policy, read from each blocked resource's `PolicyDetails` in the audit record: the policy's
  name, or its id, or its type where the record names neither (*Purview policy (not named)*). Only policies whose
  outcome was other than None. An interaction blocked by two policies counts under each. A record whose resources
  have been purged from the audit tables keeps its block in the totals and is counted as *Policy not recorded*. Each
  bar opens *Flagged interactions* filtered to that policy, with the same count.
- **The policy and the label on each flagged interaction.** *Flagged interactions* has two new columns, in the page
  and its CSV: *Blocked by policy* (each policy, with the rule that matched where the record names one) and *Most
  sensitive label* (of the labels on content the interaction read, the one ranked most sensitive on Admin ›
  Reference data, ranked when the page is read). It can be filtered by either: a line of the labels the period's
  flags have, with *No labeled content*, and a line of the policies. The kind and triage links keep the filters.
- **Web searches, apart from the signals.** *Security signals* has a *Web searches* figure (interactions grounded in
  a public web search, with their share of all interactions) and a *Web searches over time* chart of its own. They
  are use, not a threat: web searches are not in the signals chart, its totals, the rates by unit or the people
  involved. The figure does not link, as there is no list of web searches.
- **What the page covers.** A last panel on *Security signals*, *Which Purview signals this page covers*, lists each
  Purview AI signal with where it is (this page, Compliance, a page that needs a setting) and what each one not
  covered would take: non-Microsoft AI apps, admin changes to Copilot settings, plugins and promptbooks, sensitive
  info types in prompts and responses, risky AI usage and unethical AI interactions. docs/SECURITY-COVERAGE.md has the
  same list with the detail and its sources.
- **The refresh keeps what lies behind each flag.** `dash.usp_RefreshDashboard` writes `dash.FlaggedItem` beside
  `dash.FlaggedInteraction`: the policy, the policy with its rule, and the label ids of each flagged interaction, for
  the days it refreshes, or every day when the table is empty.
- **Demo data.** The demo's blocked payroll file is labeled Highly Confidential and carries one of three policy
  details: a policy named with its rule, the same beside a second policy whose outcome was None, and one that names
  no policy.

### Known limits
- The policy is read from what Purview writes in `PolicyDetails`, which Microsoft documents only as able to include
  the policy's id, name and rules. Where a tenant's records carry only the policy type and outcome, every block is
  counted under *Purview policy (not named)*.
- Labels are those on content the interaction read (`bi.FactAccessedResource`), as Compliance counts them; the label
  of the prompt or response itself is not among them.
- Not run on IIS, behind a load balancer, with Entra sign-in or on the client's data, and the site was not run at all:
  the build machine had no Windows or Entra sign-in. Tried on a demo database of 1,200 people, with the pages' own
  queries: each of the three policy bars (40, 31 and 31 interactions) matched the list it opens, and together they
  matched the 102 blocked resources; a policy with an outcome of None was left out; each flagged interaction had its
  most sensitive label or none; and the 7,755 web searches matched the interactions grounded in one, apart from the
  25 jailbreak attempts and 13 prompt injections. The SQL integration suite checks the refresh's rows, and an install
  over 3.9.7 ends with the schema a new install has.
- Privacy mode, a team narrower than the whole organization and the minimum group size are not changed by these
  panels (no person or group is named on *Security signals*); they were not tried on a running site.

## [3.9.7] - 2026-12-07

The agent onboarding tracker's pages get a section of their own. Agent registry, Onboarding tracker check and COE
Measures (renamed from CoE measures) leave the Agents section for a new one, **Agent onboarding**, so they can be given
to the people who run onboarding and not to everyone with Agents. Granting it gives Agents too; Agents alone does not
open it. And it is not limited by the organization's structure or by level: everyone who has it sees the whole
organization's agents being onboarded.

**This changes who sees the three pages.** In 3.9.6 anyone with Agents saw them. From 3.9.7 they are shown only to
people (or groups, or profiles) with Agent onboarding ticked on Admin › Access. Nobody is given it by the upgrade:
after installing, tick it for the people who should keep the pages. Nothing else about anyone's access changes.

**Install over 3.9.3, 3.9.4, 3.9.5 or 3.9.6** (the change bundle runs from v3.9.3, so it serves all four):
1. On the job server, where the bundle is split, run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard`
   once (with `-Database`, `-LicenseDatabase`, `-ActivityDatabase` and `-TrustServerCertificate` as before). From
   3.9.6 it changes one stored procedure (`dash.usp_ConvertOlderRoles` learns the new section) and adds no table,
   column or setting; from 3.9.3 to 3.9.5 it also adds 3.9.6's seven tracker tables and nine settings.
2. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md). The Workbench's database and
   worker are not touched.
3. On Admin › Access, tick **Agent onboarding** for whoever should see the three pages.

### Changed
- **Agent onboarding is a section of its own.** The menu has a new header, Agent onboarding, right after Agents, with
  Agent registry, Onboarding tracker check and COE Measures under it, in a color of its own. The pages keep their
  addresses (`/agents/registry`, `/agents/tracker`, `/agents/coe`), so links, Reports shown, beta switches and help
  texts keep working. Like every section it needs a grant: without one the header is not in the menu and the pages
  say the section is not among those granted, whatever the person's level.
- **Granting it gives Agents too, and not the other way round.** Its pages open the agents they list, so ticking
  Agent onboarding on Admin › Access (for a person, a group or a profile) also gives Agents, and the save stores
  both. `Invoke-CopilotMaintenance.ps1 -Task GrantRole -Sections agent-onboarding` does the same. Agents alone, the
  older Agents role and Organization do not open it. The profiles offered to start from are unchanged.
- **It always shows the whole organization.** Everyone who has the section sees every agent being onboarded on its
  three pages, whatever their level or team and whether the grant says *Their own team* or *Whole organization*;
  someone outside the directory who is granted it sees them too. Only those pages: the Agents section it brings, and
  any other section ticked with it, show what the grant says. The section's box and its information icon say so,
  *Check someone's access* shows *Whole organization* beside it, and a grant for the person's own team is listed as
  "their own team, Agent onboarding always the whole organization". A team can still be chosen on the pages to
  narrow them.
- **CoE measures is now COE Measures**, on the page, in the menu and wherever another page names it.

### Known limits
- **Nobody is moved to the new section by the upgrade.** People who saw the three pages through Agents stop seeing
  them until Agent onboarding is ticked for them; the installer does not guess who they should be.
- Not run on IIS, behind a load balancer, with Entra sign-in or on the client's data. Tried on a local site, on a
  demo database of 24 tracker rows: an administrator with no section granted was refused the three pages, in the
  words every section's refusal uses; ticking Agent onboarding on Admin › Access stored Agents with it; a level 4
  manager with five people under them, granted the section for their own team with the maintenance script, saw the
  same 45 agents, the same figures and the same CSV on all three pages as the top of the organization, and their
  own team on the Agents pages; someone with Agents alone was refused the three pages and kept every Agents page;
  *Check someone's access* showed *Whole organization* beside Agent onboarding and *Their own part* beside Agents;
  and the 27 linked figures on the three pages each opened a list of the same count.
- Someone outside the directory, a grant through a group or a profile, privacy mode and the page's emailed copy
  follow the same rule and are covered by tests; they were not tried on a running site.
- What the three pages show did not change, only who may open them and how much of the organization they cover.
- **The Asset reused field still counts any value as reused**, so a Yes/No column mapped to it counts "No" as
  reused. Leave the field unmapped for a Yes/No column, or make the list's column name the asset.

## [3.9.6] - 2026-12-07

The center of excellence's agent onboarding tracker, read into AI Insights, and four changes to Leadership's lists
of a manager's own people. Where the center of excellence keeps a SharePoint list of the agents it onboards, the
nightly run can now read it, link each row to every copy of its agent, and report on it: a registry of onboarded
agents, a check of where the list and the tenant disagree, and the center of excellence's 13 measures. The list stays
the place people edit; AI Insights only reads it. A script adds the columns the read looks for to the list. In
Leadership, two cards change places, My people's agents lists only what a manager's people created or own, the time
range reads as a period or two dates, and a person's name opens their details.

**Install over 3.9.3, 3.9.4 or 3.9.5** (the change bundle runs from v3.9.3, so it serves all three):
1. On the job server, where the bundle is split, run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard`
   once (with `-Database`, `-LicenseDatabase`, `-ActivityDatabase` and `-TrustServerCertificate` as before). It adds
   seven tables for the tracker (`dash.AgentTracker`, `dash.AgentTrackerAgent`, `dash.AgentTrackerControl`,
   `dash.AgentReuseAsset`, `dash.AgentTrackerLoad`, `dash.AgentTrackerColumn`, `dash.AgentTrackerControlColumn`) and
   nine settings. No table is changed, nothing rebuilt.
2. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md). The Workbench's database and
   worker are not touched.
3. Optional, to read the tracker: add the columns to the list (`.\tools\Add-AgentTrackerColumns.ps1 -SiteUrl <site>
   -List <list> -WhatIf`, then without `-WhatIf`); give the agent workbook's app read access to the tracker's site
   (SharePoint `Sites.Selected`, read); name `AgentTrackerSiteUrl` and `AgentTrackerList` (and
   `AgentTrackerAssetList` for the reuse catalog) in `copilot-audit.settings.psd1`; then map the list's columns and
   set the rules on Admin › Agent tracker. Until the settings name a list the nightly run is as it was, and the three
   new pages say the tracker has not been loaded.

### Added
- **The agent onboarding tracker, read each night.** `tools\Import-AgentTracker.ps1` reads the SharePoint list (as
  the agent workbook's app, or one of its own) into `dash.AgentTracker`, with each row's review answers and the reuse
  catalog list beside it. It runs after the agent workbook, as an optional step: a failure is recorded and the run
  goes on. The copy is replaced whole in one transaction, and a list that suddenly shrinks is refused
  (`AgentTrackerMaxDropPercent`, `-AllowDrop`). The list's columns are found by display name, so a renamed column is
  fixed on a page and read the next night; a mapped column the list does not have is left empty and named in the
  load's record. Where SharePoint cannot be read, `-Path` loads the list's CSV export. Nothing is ever written to the
  list.
- **A row links to every copy of its agent.** Onboarding copies an agent from one environment to the next (personal,
  development, then production), and each copy has its own agent ID. A row links to every copy found in the agent
  inventory: by the IDs in its agent ID column (one or several, one on each line), else by its name in each
  environment, with the owner where two agents share the name. Where a name is still shared, the row links to none
  and is listed for the center of excellence to settle. The copy that counts for status, people and the production
  checks is the one in an environment named as production on Admin › Agent tracker, else the one the agent workbook
  lists as in production.
- **Agents › Agent registry.** One line for each onboarded agent: the tracker's columns (owners, business area, use
  case, category, lifecycle stage, dates, value, reviews, next action, exceptions) beside what the tenant shows (the
  agent's ID, environment, owner, status, people and copies), with agents in the inventory that are not on the
  tracker. Filters, search, sorting and CSV.
- **Agents › Onboarding tracker check.** Where the two disagree: a row with no agent found, a name several agents
  share, a row linked by name only, an agent in production that is not on the tracker, a production stage with no
  production copy, a production copy whose stage says otherwise, a technical owner who differs or has left, an agent
  shared with more people than the list says, and one agent on several rows (a viewer without the whole
  organization is given the names of the rows in their part of it, and a count of the others). A second list gives
  every row with the agent IDs found for it, as a CSV to paste into the list's agent ID column.
- **Agents › CoE measures.** Thirteen measures, each with its definition, the counts behind it and a link to the
  rows that make it up: qualified demand, production solutions, time to production, value defined, validated hours
  returned, validated financial value, reuse rate, reusable assets, delivery hours avoided, governance compliance,
  governance exceptions, overdue lifecycle reviews and ownership coverage. A measure whose column is not read yet
  says *Not recorded yet* instead of a zero. The list a measure opens repeats the measure's figure and how it is
  worked out above its rows.
- **Admin › Agent tracker** (under Settings). The last load; which list column each of the 34 fields is read from;
  the review columns and which are required for governance compliance; and the rules of the measures and the checks:
  the answers that count a review as met, the review that makes a row qualified, the stages that mean production and
  that close a row, the production environments, the categories left out of value and reuse, the months between
  reviews, and the reuse catalog's approved statuses and columns. Every save is in the audit log. No SQL by hand.
- **`tools\Add-AgentTrackerColumns.ps1`.** Adds to the SharePoint list the columns the read looks for and the list
  does not have: the agent ID, the business owner, the intake and production dates, then the value, reuse, review,
  action and exception columns, 23 in all. `-Priority 1`, `2` or `3` chooses how many; `-AssetList` makes *Reused
  Asset* a lookup to the reuse catalog; `-BenefitTypeChoice`, `-NextActionChoice` and `-GovernanceStatusChoice` take
  the list's own choices; `-WhatIf` lists what it would add. It only adds: a column already on the list by display
  name is left as it is, and nothing is renamed, changed or removed. It is run by someone who may change the list's
  settings (PnP PowerShell, signed in through the organization's app registration, or as an app with a
  certificate); the nightly read's app has read access only.
- **Leadership › Person details.** A name on My people's usage opens that person's details: the directory and
  license record, days active, interactions a day active and in the period, use over time, and each interaction with
  when, its app, its agent and whether it searched the web. There is no box to type a name: the person comes from the
  link and must report to the viewer, at any depth, in the directory as it stands today (checked for the signed-in
  account, never a value from the address). Anyone else, a sign-in that does not exist and the viewer themself get
  the same refusal. It is open as the two lists are (Leadership with *Show the lists that name people* ticked,
  administrators too; closed in privacy mode; it can be turned off or marked Beta), every look and download is in the
  audit log with whose details they were, and it cannot be subscribed to. It leaves out what Person record keeps for
  the Compliance role: the security signals, the labeled content touched, the resources read and the record IDs.
  When the list was shown with dates of the viewer's own, Person details opens for the same dates, so its figures
  are the ones on the person's row; it says so above the trend, and choosing a period leaves them.

### Changed
- **My people's agents lists only the agents a manager's people created or own.** The box that chose between
  created, owned and used is gone, `rel` in the address is ignored, and the column that told the two apart is gone
  from the page, its CSV and its email. Its cards are Agents and Interactions. Ad hoc reporting's Agent usage keeps
  all its choices and cards.
- **The cards of User usage: *Licensed, no use* and *No use* have changed places.** *Licensed, no use* is now third
  and *No use* fifth, on My people's usage and on Ad hoc reporting's User usage, which share them.
- **A period or two dates.** On the Ad hoc and Leadership lists the time range shows *or* between Period and From /
  To. Filling both dates empties Period, which then shows *Your own dates*; choosing a period clears the dates.
  Without script the dates win, as before, and an empty period is the default period.
- **A headline figure can carry its own help.** The registry and the measures use it for a definition next to a
  note; no other page changes.

### Known limits
- Not run on IIS, behind a load balancer, with Entra sign-in or on the client's data.
- **The read from SharePoint was not run**: there is no SharePoint list on the build PC. The loader was tested from
  the list's CSV export into SQL Server (the linking, the load's record, the refusal of a list that shrank), and its
  SharePoint call follows the agent workbook's. The first nightly read on the client's list is the first real one;
  Admin › Agent tracker shows what it found, and a failure leaves the run going.
- **`Add-AgentTrackerColumns.ps1` was not run against a list.** Its 23 column definitions and its plan (what is
  skipped, what is added, a clashing internal name) are tested; the adding itself is PnP's `Add-PnPFieldFromXml`.
  Run it with `-WhatIf` first.
- The three tracker pages were tried on a demo database of 24 tracker rows: the 13 measures matched figures worked
  out by hand and every measure's link opened a list of the same count, as an administrator with the whole
  organization and as a manager without it. Their speed on a large tenant was not measured; they read the tracker
  (hundreds of rows) and the agent inventory, not the interactions.
- A viewer without the whole organization sees a tracker row only when its technical owner, its business owner or
  its agent's owner is in their part of the organization. Where one agent is on several rows and some of them are
  outside it, the check names the rows the viewer may see and says how many others there are, never which. The line
  about the last load (when, how many rows) shows to everyone with the Agents section.
- The intake form is not read: a flow that copies its fields onto the tracker row is the way in. Value, reviews and
  exceptions are edited on the list, never in AI Insights.
- Person details and the Leadership changes were tried on a local site as two managers and an administrator. No
  email of the changed lists was sent; privacy mode closing Person details is covered by tests.

## [3.9.5] - 2026-12-07

Lists by email, two lists for managers, and three smaller things. The Copilot Seat Management reports can be
subscribed to, and come with their list as a file. Leadership has two new reports, a manager's own people with their
Copilot use and license, and the agents those people created, own or used; both can be emailed with their list. The
message people without access see can be written by an administrator. The Copilot Seat Management pages can be marked
Beta. And the Manager box of Ad hoc reporting offers names again.

**Install over 3.9.3 or 3.9.4** (the change bundle runs from v3.9.3, so it serves both): build and deploy the
dashboard to every web server (docs\BUILD-FROM-SOURCE.md). Nothing changes in either database or on the job server,
and the Workbench's worker need not be built again. **After the upgrade nobody sees the two new Leadership lists until
a grant gives them Leadership with *Show the lists that name people* ticked** (Admin › Access, on a grant or a
profile); someone whose grant already has both sees them at once. To try them with a few people first, mark them Beta
in Admin › Reports shown.

### Added
- **Copilot Seat Management reports by email, with the list.** **Email me this report** is now above Copilot seats, a
  line of business's seats and its Copilot Studio, Reservation summary, Seat chargeback, Hierarchy audit, Exception
  report, New hire report, Detailed audit and Duplicate review. It opens *My subscriptions* with the report and its
  filters ready; the person chooses every weekday, weekly or monthly, and the time. The email holds the headline
  figures, the first 50 records in up to seven columns, and the whole list, with every column, as a CSV file attached:
  zipped when over 1 MB, and left out, with a link to the report, when even zipped it is over 7 MB. A seat report has
  no period: it is the list as it stands at each send (a certified month chosen on Seat chargeback is not kept). It is
  built for the person through the checks its page makes, in the same order: Copilot Seat Management on, the person
  recorded in it and not disabled, the page open in the Workbench's mode, not turned off, not in beta for them, and
  the seat roles the page asks for. That is checked when they subscribe and again at every send; a refusal sends
  nothing and pauses the subscription saying why, and each list sent is in the audit log (*Email*). It goes only to
  the person's own address. The seat pages for setup and operations (Hierarchy mapping, Seat findings, Sync, Lines of
  business, Seat groups, roles and settings) cannot be subscribed to.
- **Leadership › My people's usage.** Everyone who reports to the person, at any depth, by name: interactions, those
  in Copilot Chat, premium interactions, sessions, days active, first and last use, and whether they hold a Copilot
  license today, with headline figures that open the list behind them, filters for who used Copilot and who is
  licensed, search, sorting and CSV. It is Ad hoc reporting's User usage with whose people fixed: always the viewer's
  own reporting line as the directory has it today. No manager, line of business or group can be chosen, and one put
  in the address is ignored.
- **Leadership › My people's agents.** The agents those people created or own, and the agents they used: type,
  creator, owner, environment, created, how many of them used each and how often, and last use; filters for created
  or owned, used, both or not used, and for the type. Ad hoc reporting's Agent usage, with whose people fixed the same
  way. An agent's own page is linked only for someone who has the Agents section.
- **A time range on both.** A period of the last 7, 14, 30, 90, 180, 365 or 730 days, or all the data, ending on the
  latest day loaded; or From and To dates of the person's own, both days included, which are used in place of the
  period until cleared.
- **Both by email, with the list.** They can be subscribed to as any report, and the email carries the list as the
  seat reports' does. It covers the period chosen, as it stands at each send, and keeps the filters; dates of the
  person's own are not kept.
- **Who sees the two lists.** They name people, so they are shown only to someone granted Leadership with *Show the
  lists that name people* ticked; Leadership without the tick shows the section and neither list, and an administrator
  needs the tick as anyone does. *Whole organization* does not widen them. Privacy mode closes both. Either can be
  turned off or marked Beta in Admin › Reports shown, and Admin › Access › *Check access* shows *Named people* for
  Leadership. The Ad hoc reporting pages still need their role.
- **Your own message for people without access.** Admin › Access › *Rules* › *Message for people without access*: a
  heading (up to 100 characters), a message (up to 2,000) and whether the administrators are named with it. On the
  start page it replaces the standard wording for someone signed in with nothing granted; on a report, an Admin page
  or a Copilot Seat Management page that refuses someone, it follows the reason the page gives, which stays. It is
  plain text: each line is a paragraph, web addresses (https and http) and email addresses become links, and anything
  else typed, HTML included, is shown as typed. Left empty, the standard wording is used as before. The form shows
  the message as people will see it.
- **Copilot Seat Management pages in beta.** Admin › Reports shown lists the seat pages last, each with **Beta**
  beside it as a report has. A seat page in beta is shown only to full administrators and to the people holding
  Preview, with a *Beta* badge, and only where their seat roles open it already: Preview gives no seat access. For
  everyone else it is out of the menu and answers that it is in beta. Each seat report has its own mark. **Copilot
  seats** can be marked Beta but not turned off; in beta it closes Copilot seats and the pages of each line of
  business beneath it, not the reports. A page turned off stays off for everyone, beta or not. A subscription to a
  seat report that goes into beta pauses for someone it is no longer open to. The daily brief's link to Reservation
  summary is left out for someone it is closed to. A Preview grant made before 3.2.0 that names some reports opens
  those only, and no seat page.

### Fixed
- **The Manager box of Ad hoc reporting offered no names.** On Agent usage and User usage, typing three letters of a
  name did nothing. A box that takes a person asks its page for names, and each page says whose names it may offer;
  these two drew the box without saying, so every search was answered "not found" and nothing was offered. The page
  still took a manager typed in full. They now offer anyone in the directory with people reporting to them, each with the
  size of their organization, which is whom the page takes: the Ad hoc reporting role opens any manager's
  organization. A test now fails for any page that draws a name box without saying whose names it offers.

### Changed
- **A report's own From and To dates are not kept with a subscription.** Only the two new Leadership lists have them.
  An email on a schedule covers its period, which moves.
- **69 of the 96 report pages can be subscribed to** (docs\DASHBOARD.md and docs\OPERATIONS.md said 54 of 77, a count
  from 3.2.0).

### Known limits
- Not run on IIS, behind a load balancer, with Entra sign-in or on the client's data. Tried on a local site: the
  five kinds of email (New hire report, Exception report, Duplicate review, My people's usage, My people's agents)
  were subscribed to, sent with *Send me one now* to a local mail catcher and read, with their attachment; the
  Leadership lists were opened by an administrator and by a manager, with and without the tick, with every kind of
  time range, and with another manager put in the address (the list did not change); the message for people without
  access was saved and read as a person with nothing granted; a seat page was marked Beta and opened by an
  administrator and by someone else. No email was sent through Exchange Online or a real relay, and no mail client
  showed one.
- Privacy mode closing the two Leadership lists, a seat subscription pausing when its page goes into beta or its seat
  role is taken away, and an attachment zipped or left out for its size are covered by tests and were not tried on a
  running site.
- Speed was measured on a synthetic database of 210,000 people: for a manager of 69,999, My people's usage took 1.0
  to 1.5 seconds uncached and My people's agents 0.9 to 3.9 seconds; the CSV of all 69,999 took 1.9 seconds (9 MB,
  which an email sends zipped). A list email is built fresh for the person at each send, not from the page cache.
- An email shows the first 50 records; the rest are in the file. A list whose file is over 7 MB zipped is not
  attached, and the email says so.
- A seat page's subscription is checked with the person's access as the sender finds it without their sign-in, as
  every subscription is. Someone whose seat access comes only while they are signed in is refused when subscribing.
- On Copilot Seat Management pages the menu still lists AI Insights reports that are turned off or in beta for the
  person; opening one is refused as before. That was so before this release and is not changed by it.

## [3.9.4] - 2026-12-07

Three fixes. Saving on Admin › Reports shown and Admin › Access no longer fails with a reference when the page has
been open for a while; a new top of the organization can be saved on Access; and Ad hoc reporting's Agent usage
answers in about a second on a workbook of thousands of agents. Nobody sees more or less than before.

**Install over 3.9.3** (the change bundle runs from v3.9.3): build and deploy the dashboard to every web server
(docs\BUILD-FROM-SOURCE.md). Nothing changes in either database or on the job server, and the Workbench's worker need
not be built again. A server that took the 3.9.3 fixes bundle already has the Agent usage change; this bundle carries
the same file again.

### Fixed
- **"Not changed: it failed. Reference ..." on saving Reports shown or Access.** Where Copilot Seat Management (the
  Workbench) is set up. An admin change runs in one transaction on AI Insights' database, with its audit row. Some
  changes ask, inside it, what the Workbench is used for (Copilot seats only, or all of it): Reports shown's Save, and
  on Access the editor's Save, Remove all and Remove everything from the selected. Each web server keeps that answer
  for 30 seconds and then reads it again from the Workbench's database. When it had run out (the page open for more than
  half a minute, and no other page asked of that server meanwhile), the read opened a connection to the second
  database inside the transaction, which may not span two. The read's failure was let go, as it is meant to be, but
  it had already ended the transaction, and the change failed at its next statement. A quick save worked; one made
  after reading the page did not, and with few people using the site that was most of them. A connection to the
  Workbench's database now never joins a caller's transaction, so nothing an AI Insights change reads from the
  Workbench can end it. The Workbench's own changes keep the transaction of their own they always had. Until a server
  is upgraded: load the page again and save within half a minute.
- **A new top of the organization could not be saved.** Access › Rules, the top of the organization (OrgTopUpn): the
  save answered "Not changed: it failed" with a reference, every time on a test database, with or without the
  Workbench. A new top moves everyone's level, so the save rebuilt the org chart at once, inside the change's transaction; the
  refresh procedure commits as it goes and does not run inside a caller's transaction. The setting and its audit row
  are now saved first, and the rebuild runs straight after, with an audit entry of its own. If the rebuild fails, the
  setting stays saved and the page says so, with a reference: the nightly refresh rebuilds the org chart, and so does
  Admin › Health › Refresh the last 7 days. The minimum group size on the same form was never affected on its own.
  Until a server is upgraded, the maintenance task sets a new top (docs\OPERATIONS.md, `-Task SetOrgTop`).
- **Ad hoc reporting › Agent usage took minutes, or stopped with "Something went wrong".** To show who created each
  agent, the page read the agent workbook's whole sheet again for every agent the workbook lists. On a test workbook
  of 19,000 agents that one step took 49 of the query's 53 seconds on a test server, and past the page's two minutes on
  a busier one. The sheet is now read once for all agents, into an indexed table, and the agents the group used but
  does not own find their workbook row in one pass. The same query took under a second, with the same rows: 6,159
  before and after on a 200-million-row test database. The figures, the filters, the CSV and who may open the page
  are unchanged. Where the sheet lists one agent id twice with two creators, the page now always shows the same one
  (the first by name); before, it could show either.

### Known limits
- Not run on IIS, behind a load balancer or on the client's data. Both failed saves were reproduced on a local site
  (on Reports shown, a save 35 seconds after the page was loaded failed every time and a quick one worked; a new top
  of the organization failed every time) and the same saves pass after the fix: Reports shown, Access's Save and
  Remove all, and a new top with its rebuild.
- Every other admin change was read for the same two faults (a second database, or work that cannot run in a
  transaction, inside the change) and none was found; they were not each run.
- A new top's rebuild is no longer undone with the setting: if it fails, the setting is saved and the org chart is
  rebuilt by the next refresh, as the page then says.
- Agent usage was measured on a synthetic workbook of 19,000 agents; a real sheet's rows may be wider.

## [3.9.3] - 2026-12-06

New hire report filled in where Entra ID holds no hire dates: the day each on-premises AD account was created now
counts as the hire date, for every seat holder. Nobody sees more or less than before.

**Install over 3.9.2** (the change bundle runs from v3.9.2): the bundle updates the job server's script and SQL file
(`tools\Export-UsersWithHierarchy-ToSql.ps1`, `sql\Create-CopilotEnrichmentSchema.sql`) where it is split; build and
deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md). No database step by hand: the nightly directory
load adds one empty column, `audit.UserDirectory.AccountCreatedUtc`, at its next run and fills it in the same run.
Nothing changes in the Workbench database. New hire report fills after that run; until then it says no date is known.
Not to wait for the night: Admin › Directory quality › Load the directory now, which the job server starts within 15
minutes.

### Fixed
- **New hire report was empty.** A seat holder is a new hire when hired within the new-hire days (Seats.NewHireDays,
  90). The hire date came from Entra ID (employeeHireDate, which the license load records); on-premises AD was asked
  only about holders the nightly directory has no manager for. So where Entra ID holds no hire dates, a new joiner who
  already had a manager had no date at all, was checked like anyone else, and the report stayed empty. The nightly
  directory load now records the day each AD account was created (AD's whenCreated, in
  `audit.UserDirectory.AccountCreatedUtc`), and the hierarchy audit takes it for any holder Entra ID has no hire date
  for. Seats.AdHireDateAttribute is as it was: an AD attribute holding the hire date, read for holders with no manager
  in the directory. *Created* there is not an AD attribute name (AD's is whenCreated) and does nothing; leave it empty.

### Changed
- **The best date known wins, and each row says which it is.** Entra ID's hire date first, then the AD attribute named
  in Seats.AdHireDateAttribute, then the day the AD account was created. Detailed audit and New hire report read
  *hired* under a name for a hire date and *AD account created* for the account's day, and their CSV has a last
  column, HireDateSource. New hire report says where its dates come from, and, when no holder has any date, says so
  and why in place of an empty list. For a holder with no manager in the directory, Entra ID's hire date now wins over
  the day AD gives; before, whichever was read first was kept.

### Known limits
- Not run against a real Active Directory: the load's reading of whenCreated is tested on values shaped like a
  directory search's (a date, and AD's own text form), and the audit on a local site with test dates. Not tested on
  IIS or on the client's data.
- The day an account was created stands in for a hire date. A rehire, or a contractor who becomes staff, keeps an old
  account and is not counted as new; an account made ahead of the start date counts from the day it was made. Where a
  true hire date matters, fill in employeeHireDate in Entra ID: it wins.
- An account made again counts as new, and is exempt from the hierarchy rule for the new-hire days: after a move
  between domains, after an account is deleted and made again, or for a person loaded from another users' domain,
  whose date is that account's own. Before this release only holders the directory could not place were dated from AD.
- whenCreated is read as UTC, and a day counts by its UTC date, so a holder can enter or leave the report some hours
  from midnight local time.
- A month certified before this release keeps its frozen audit as it was: its rows carry no source for their dates.

## [3.9.2] - 2026-12-05

A way back into Copilot Seat Management when nobody can give a role, and three small things administrators asked for: a
link of your own in the header, single seat pages turned off in Reports shown, and a tidier access form. Apart from the
first, which is an exception made on purpose, nobody sees more or less than before.

**Install over 3.9.1.** No database step. Build and deploy the dashboard to every web server
(docs\BUILD-FROM-SOURCE.md), as before. A server that took the *fixes on 3.9.1* bundle has the same code: 3.9.2 adds
this entry and the documents.

### Added
- **The way back into Copilot Seat Management.** Seat roles are given by the Platform Owner, and a person is known to
  the Workbench by the user principal name or object ID the directory records. So a Platform Owner who ended their own
  role, on a site whose administrator accounts the directory has no person for, left nobody able to give it back: every
  seat page answered *This page is not available to you*. Now an account the site's configuration makes an
  administrator (named in `Insights:BootstrapAdmins`, in a group named there, or holding the Entra app role) is let
  into the Workbench whatever the directory knows of it, and holds Platform Owner. The role is recorded at that
  account's first visit to a Workbench page, as a role like any other (the seat commands read roles from the database),
  with its row in the Workbench's audit log. Ended on the roles page, it is given again at the account's next visit; to
  take it away for good, remove the account from the configuration on every web server, recycle the app pool, then end
  the role on the roles page, which says so above its list. An account the directory has no person for is listed under
  its sign-in name, with no mail address. An account the configuration does not name is refused as before.

  **On a server still on 3.9.1**, the way back without this release: map the administrator account to its own user
  principal name in `Insights:IdentityMap` (appsettings.Production.json, every web server), recycle the app pool, and
  name the Platform Owner on Seat management roles, which offers that while nobody holds the role.
- **A link of your own in the header.** Admin › Targets and assumptions › General › *Header link*: a label (up to 60
  characters) and an address starting with https:// or http://. It shows beside the dashboard's name on every page, for
  everyone, and opens in a new tab. Empty both boxes and save to remove it. Kept in `dash.Setting`
  (`HeaderLinkLabel`, `HeaderLinkUrl`), made at the first save, and each change is in the audit log.
- **Single seat pages turned off.** Admin › Reports shown has a *Copilot Seat Management* card where the Workbench is set
  up, with a box for each of nine pages: Reservation summary, Hierarchy audit, Exception report, New hire report,
  Detailed audit, Duplicate review, Hierarchy mapping, Seat findings, Sync and freshness. A page turned off leaves
  everyone's menu, the buttons between the audit's pages no longer offer it, and its address says *turned off* and who
  can turn it back on; a form posted to it is refused. Each is turned off alone: Hierarchy audit off leaves the pages
  listed under it. Copilot seats and the setup pages (Lines of business, Seat groups, Seat management roles and
  settings) cannot be turned off, and a seat page cannot be marked Beta.

### Changed
- **Admin › Access › Add or change access opens on a user.** Type showed Group first; it now shows User, on the
  Profiles tab's form as well. The Person box, Type, the Entra group box and the Open button sit level: each label's
  info icon is beside its words, where a long label used to push its last word to a second line.

### Known limits
- Not tested on IIS, with Kerberos, with real Windows or Entra groups, or on the client's data. The way back in was
  checked on a local test site as an account the directory has no person for: named in the configuration it opened the
  seat pages and the roles page, with one role row and one audit row, six requests at once included; not named, it was
  refused. A seat action as that account (setting a reservation, certifying a month) was not run on a site.
- The Platform Owner role the configuration gives is recorded when the account first opens a Workbench page, not when
  it is added to the configuration, and stays recorded after the account is removed from the configuration until
  someone ends it on the roles page. With the whole Workbench turned on, the role carries everything a Platform Owner
  may do there.
- A person recorded under a sign-in name becomes a second person if the directory later matches that account to a user
  principal name. Both hold the role while the configuration names the account; end the older one on the roles page.
- A seat page turned off still shows to nobody, administrators included, and New hires can still be listed as a filter
  of Detailed audit unless that page is turned off too.
- Ending the last Platform Owner's role is still not refused: the configured administrators are the way back.
- The audit log keeps a very long form value (Reports shown's list of ticked pages) cut short, ending in an ellipsis,
  as before: *What changed* shows the start of the list, and Reports shown itself shows what is on.

## [3.9.1] - 2026-12-05

The menu's Admin section is for dashboard administrators only. Someone who holds the Platform Owner or Steering seat
role and no Admin grant no longer sees an Admin heading over the setup pages that role opens. Nobody sees more or
less than before.

**Install over 3.9.0.** No database step. Build and deploy the dashboard to every web server
(docs\BUILD-FROM-SOURCE.md), as before.

### Fixed
- **Admin in the menu of someone who is not an administrator.** 3.9.0 listed the Workbench's setup pages under the
  menu's Admin section for everyone who could open one. With seats only the Platform Owner and Steering open three of
  them (Seat groups, Seat management roles, Seat management settings), so their menu showed *Admin* with three
  entries, which read as a right they do not hold. Now the Admin section shows only to someone with at least one of
  the dashboard's own Admin pages: an Admin grant, whole or limited to pages, or an account the site's configuration
  names. Anyone else finds those pages where they were before 3.9.0: in Copilot Seat Management, or in Workbench
  settings with the whole Workbench turned on. For them the line above each page's title names that section, the
  links at the foot of the page are that section's, and no strip of an Admin entry is drawn. Administrators keep the
  six entries as in 3.9.0. Every page keeps its address and its rule.

- **Check access says when you are an administrator through the site's configuration.** An account named in
  `Insights:BootstrapAdmins`, in a group named there, or holding the Entra app role, is a full administrator with no
  grant to show for it, so Check access listed no Admin role for a person whose menu had every Admin page. When that
  person checks their own access, the page now says *You are a full administrator through the site's configuration*,
  names the account they are signed in with, and says where to remove it. It asks the sign-in itself, by the rule that
  gives Admin at sign-in, so it says so only when the configuration is the reason.

### Changed
- **A seat page has one name.** With seats only, the menu, the page's heading and the browser tab now agree: **Seat
  management roles** (the menu said Workbench roles, the page Central roles), **Seat management settings** (both said
  Settings), **Seat groups** (the page said Copilot seat groups) and **Seat findings** (the page said Drift and
  findings). With the whole Workbench the two setup pages are Workbench roles and Workbench settings.
- **The line above a seat page's title is the section your own menu lists the page in.** Seat findings and Sync and
  freshness named Governance operations, a section the menu does not have with seats only; they now name Copilot
  Seat Management. One piece of code answers it for every page, from the menu itself.

### Known limits
- Not tested on IIS, with Kerberos, with real Windows or Entra groups, or on the client's data. The menus, the line
  above each title and Check access were checked on local test sites as three people: a Platform Owner with no Admin
  grant, an administrator by grant, and an administrator by the site's configuration.
- With the whole Workbench turned on, the menu and the page names were checked by tests, not page by page on a site.
  There, someone who is not an administrator finds the settings page in the menu as *Settings*, under the Workbench
  settings section, while its heading reads Workbench settings.
- Check access says *through the site's configuration* only to a configured administrator checking their own access.
  For anyone else it reads the grants, as before, and cannot tell whether the configuration names them.
- As in 3.9.0, a seat role is given on the Seat management roles page and the pages it needs are ticked in the access
  editor: two places, each naming the other.

## [3.9.0] - 2026-12-04

A simpler dashboard to run. A save, a search or a page of a list no longer jumps to the top of the page. The long
Admin pages show one group of panels at a time. Access is managed in one place, with one editor per person or group.
The Admin menu has six entries in place of fifteen, and the Workbench's admin pages are among them, so the two read
as one product. Nobody sees more or less than before.

**Install over 3.8.0, 3.8.1, 3.8.2, 3.8.3 or 3.8.4** (the change bundle runs from v3.8.0).
1. On the job server, split the bundle with Split-ChangeBundle.ps1. It updates the installer and the SQL files.
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, with `-Database` and `-TrustServerCertificate`
   as your server needs. It adds one empty table, `dash.RoleConversion`, and one procedure, then turns the older role
   grants into section grants where that is exactly the same access, and says how many it converted and how many it
   left. Add `-KeepOlderRoles` to leave them all as they are. Nothing is rebuilt. Coming from before 3.8.4, the same
   run also does 3.8.4's database step.
3. Workbench database: nothing for 3.9.0. Coming from before 3.8.4, run
   `governance\src\Governance.Database\Scripts\070-seats.sql` in SSMS on the Workbench database, as 3.8.4 says.
4. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md), as before.

### Changed
- **The page stays where you were.** After a save, a search, a sort, a filter or a page of a list, the page opens at
  the same place, on every page of the dashboard and the Workbench. The result of a save ("Saved: ...") shows in the
  panel that was changed, not at the top of the page. With script turned off, the page opens at that panel.
  A link that says where to open (a figure's list, *Change it* beside an assumption) still opens there.
- **Long Admin pages are in tabs**, under the page's title: Health, Access, Directory quality, Email, Alerts and
  digests, Targets and assumptions, Reference data, and Classifications and events. A tab is a link, so it works
  without script, can be bookmarked, and a save returns to it.
- **Help is one click away, not in the way.** An Admin page's introduction is behind the (i) beside its title, and a
  panel's explanation behind its (i) or under *About this*.
- **The general settings moved from Access to Targets and assumptions** (*General* tab): the default period,
  unused-after days, the grace days of a disabled account, the Copilot license price and currency, the
  pay-as-you-go cost and the time zone. Access keeps the top of the organization and the minimum group size.
  **For an administrator limited to some Admin pages:** these settings are now changed with *Targets and
  assumptions* ticked; *Access* alone no longer reaches them.
- **Access is one page in four tabs:** People and groups, Profiles, Rules, and Check access.
  - **One editor per person or group.** *Edit* beside a holder, or *Add or change access*, shows everything they
    hold and saves it in one step: a profile first, then sections of their own, the other roles, and for Admin its
    pages. It replaces the step-by-step *Grant access* form and the separate role and profile forms.
  - **Profiles** were a page of their own (Admin › Access profiles). `/admin/profiles` forwards to the tab.
  - **Rules** holds who can open the dashboard, the levels never on revoke or train lists, the top of the
    organization and the minimum group size. *Who loses access* shows only while it lists someone.
  - **Remove all** now takes away a holder's profiles together with their roles. Before, it left the profiles.
  - **The older roles are no longer offered** (Adoption, Licensing, Security, Compliance, Agents, Enablement,
    Platforms). A section ticked with *Named people* gives the same lists. One that someone holds stays ticked until
    it is unticked, and `M -Task GrantRole` still grants them.
  - **Ad hoc reporting is offered once**, as a role under *Other roles*, in the editor and in a profile. It was also
    a box among the sections, which alone opened an empty header: every report in it needs the role. A section
    tick stored before is kept and still shown.
  - **Copilot Seat Management has one step and one name.** Where the Workbench is set up, the editor and a profile
    have a step named as the menu names it (*Copilot Seat Management*; *Governance Workbench* with the whole
    Workbench) that holds everything that opens it: the section, for a person's own line of business, and the three
    central roles, for every line of business. Before, the same things had three names: the section boxes sat under
    a *Governance Workbench* heading as *Ownership and approvals* and *Ownership registry*, the roles under *Other
    roles* as *Seat management*, and the menu said *Copilot Seat Management*. With seats only, *Ownership and
    approvals* opens nothing in the menu and is no longer offered; a tick stored before stays shown and ticked. The
    list of people and groups, the messages after a save, *Check access*, *Who loses access*, the page a refused
    person sees and the starter profiles use the same names. What is stored (`wb-registry`, `wb-ownership`,
    `Governance`, `GovernanceOperator`, `GovernanceAuditor`) and what each grant opens are unchanged.
- **The Admin menu has six entries:** Health, Access, Directory and names, Email and alerts, Settings, and Seat
  management setup. Each entry's pages are listed across the top of every one of them. Every page keeps its
  address and its rule, and an entry lists only the pages open to the viewer.
  - **A limited Admin grant keeps working as it is stored.** One limited to *Access* has People and groups, Rules
    and Check access; one limited to *Access profiles* has the Profiles tab; nothing is converted.
- **The Workbench's admin pages are in the Admin menu**, where they were a menu section named Workbench settings:
  the central roles under Access, the Workbench's settings under Settings, and Seat groups under Seat management
  setup (with the whole Workbench turned on: RACI, Workflows, SLAs and escalation, Notifications, Integrations,
  Intake switch and Wording too). They have the same title line, tabs and messages as the other Admin pages. Their
  addresses, and who may open each, are unchanged. Hierarchy mapping stays with the seat reports.
  - **Central roles** are in three tabs: People, Assignments and Entra groups. *Change* beside a person opens one
    editor that assigns the roles newly ticked and ends the ones unticked in one step, under the same rules as
    before (nobody assigns a role to themselves; a role held through an Entra group is shown and left alone). The
    stored role codes are unchanged.
  - **Seat groups** is in tabs: Seat groups, First reservations, Copilot Studio environments, Copilot SKUs and Seat
    settings. A form returns to its tab.
  - **What a change did stays in view** on Workbench pages: the message stays at the top of the window while the
    page stays where it was.
- **Sample names in the Workbench's demo data.** The demo seed, the tests, the test-tenant setup script, the Seat
  groups help text and the guides name the seat groups `SG-Copilot-License` and `SG-Copilot-<LOB>Tracking`, with
  made-up lines of business and the role wording "<LOB> Copilot license role". The License Management walkthrough
  folder (`governance/docs/license-management`) is removed. `governance/setup/Setup-TestTenant.ps1 -Steps Seats`
  creates its stand-in groups under the new names; stand-ins and demo databases made earlier keep the names they
  have. No product behavior changes.

### Added
- **Older roles become section grants, where that is exactly the same access.** `Install-CopilotAudit.ps1 -Dashboard`
  runs `dash.usp_ConvertOlderRoles`: a person's, a group's or a profile's older roles become one Sections grant only
  when the sections, the share of the organization and the named lists come out the same. The rest are left, and
  work as before, since the dashboard reads both.
  - Admin › Access › *People and groups* lists what was left under *Older roles left as they are*, each with its
    reason and a link to finish it by hand.
  - `dash.RoleConversion` keeps what was converted and what was left, and each run is one line in the audit log.
  - Run again, it converts nothing more. `-KeepOlderRoles` skips it, and `EXEC dash.usp_ConvertOlderRoles @WhatIf = 1`
    in SSMS shows what a run would do without changing anything.
- **Remove an Entra group's mapping** to a central role, on the Entra groups tab.
- **The layout check opens every tab** of the long Admin and Workbench pages and the two access editors, at 1440,
  1024 and 390 pixels wide.

### Fixed
- **The start page had no card for Copilot Seat Management**, although the menu had the section. It now has a card
  for every section of the menu.
- **On Workbench pages the question before an irreversible action was asked twice**, and a box that saves on change
  (a month, a RACI cell) sent its form twice. Each now happens once.
- A Workbench form kept its buttons disabled after the question was answered *Cancel*.
- **With Copilot seats only, *Who loses access* named people with a seat role as lacking *Ownership and approvals***,
  which opens nothing in that menu, and its button ticked that section for them. It now checks the section Copilot
  seats needs, Copilot Seat Management, and offers that.
- A profile's description named the Workbench's roles by their stored codes (*Governance*); it names them as the
  editor does.

### Known limits
- The place is kept in the browser tab for ten minutes. Opening the same page in a new tab starts at its top.
- Workbench pages keep their place with script only; without script they open at the top, or at the form sent.
- The conversion leaves an older role as it is in four cases: its holder's older roles differ on the whole
  organization; a section they already hold does not show its named lists; their sections and older roles differ on
  the whole organization; or their section grant is stored in a form this release does not know. Each is listed with
  its reason, and can be finished by hand in the editor.
- Git history and the source zips of earlier releases still carry the earlier sample names.
- A person's seat role (business owner, seat admin, Platform Owner, FinOps) is still given on the Workbench's own
  pages, and the pages it needs in the access editor: two places, each now naming the other.
- Not tested: IIS and Windows sign-in through Kerberos, a load balancer, Entra sign-in and Entra group grants
  against a live tenant, the client's own grants (the conversion was run twice on a copy of the demo data with test
  grants of every kind, and the effective access of every holder compared before and after), the whole Workbench
  (`Workbench.Scope` FULL) beyond its menu and page titles, screen readers, and browsers other than Edge.

## [3.8.4] - 2026-12-04

The dashboard is now **AI Insights**, with a new **Ad hoc reporting** section: Agent usage and User usage for any
manager's organization, line of business, AD group or Microsoft group, between two dates. Everyone sees their own
organization and the people under them. Whole-organization figures show only to those who see the whole
organization. It follows a colleague's 3.8.3, which is not in this repository; this release takes over from it.

**Install over 3.8.0, 3.8.1, 3.8.2 or 3.8.3** (the change bundle runs from v3.8.0).
1. On the job server, split the bundle with Split-ChangeBundle.ps1. It updates the scripts, `tools\Import-MicrosoftGroups.ps1` (new)
   and the SQL files.
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, with `-Database` and `-TrustServerCertificate`
   as your server needs. It widens two role checks for the new role and adds two empty tables,
   `audit.MicrosoftGroup` and `audit.MicrosoftGroupMember`. Nothing is rebuilt.
3. Workbench database: run `governance\src\Governance.Database\Scripts\070-seats.sql` in SSMS on the Workbench
   database (open it, pick the database, F5). It widens the seat group purposes with *Microsoft group for reporting*.
4. Build and deploy the dashboard to every web server (docs\BUILD-FROM-SOURCE.md), as before.
5. To move the site to `/AIInsights` and keep `/AIDashboard` working, run `dashboard\Install-CopilotInsights.ps1`
   with `-ApplicationPath /AIInsights -RedirectFrom /AIDashboard`, after removing the old application at
   `/AIDashboard` in IIS (keep its folder until the new address is checked). This is optional.
6. Optional, for Microsoft groups: see *Microsoft groups for reporting* in docs\OPERATIONS.md (an app registration of
   its own with GroupMember.Read.All, three settings, and the nightly task's account able to read
   `core.SeatGroup` in the Workbench database).

### Added
- **Ad hoc reporting**, a section and a role of its own (`AdhocReporting`), which sees the whole organization:
  - **Agent usage**: the agents a group created, own or used, with owner, created, last used, people and
    interactions.
  - **User usage**: each person with license, days active, interactions, sessions and last used.
  - The group box lists lines of business first (by name), then AD groups that track no line of business, then
    Microsoft groups, each under its own heading.
  - Any two dates can be chosen. Every headline figure opens the list behind it, and both pages export CSV.
  - **Compare two teams** moved here from Leadership, at the same address. **Person record** is listed here too: the
    role opens it as Compliance does.
  - Grant the role in Admin › Access › *Grant access* › *Other roles*, or with
    `M -Task GrantRole -Role AdhocReporting`.
  - The pages' first addresses under `/admin/...` forward to them.
- **Microsoft groups for reporting.** Add a Microsoft 365, Teams or Entra group on Workbench settings › Seat groups,
  with the purpose *Microsoft group for reporting*. Each night the job server reads its members from Entra (nested
  groups included), using an app registration of its own (`GroupsClientId`, `GroupsCertificateThumbprint`,
  `GroupsTenantId`). The step is optional and never fails the night, and it has its own delete guard
  (`MicrosoftGroupMaxDropPercent`). Try it first with `-CheckOnly`.
- **Agent inventory: a Month box** beside the period, offering each calendar month with data, newest first.
- **The installer's `-RedirectFrom`**: an old address becomes a permanent redirect to the new one, keeping the rest
  of the address and its query.

### Changed
- **The name is AI Insights**, in the header, page titles, emails and alerts. The tagline is shorter and drops the
  text after the dash. Addresses, databases, settings and file names are unchanged.
- **Who sees what.** A level 1 or level 2 leader, the Organization role or the Ad hoc reporting role sees the whole
  organization. Everyone else sees their own organization and the people under them, on every page, the Agents and
  Leadership pages included:
  - **Agents:** Agent inventory, Agents without an owner, Agent checks, Child agent usage and the daily brief's new
    agents count only the agents owned by someone in the viewer's organization, or used by it.
  - **Whole-organization pages** show only to those who see the whole organization, with no team chosen: license
    pool, budget and renewal, credit commitment, spend limits, costs and savings, AI spend across Azure, model tokens,
    AI apps beyond Copilot, AI resource detail, agent policies, and the Foundry and GitHub overview and posture
    pages. The **Licensing role no longer opens them on its own.**
  - Rollout waves' department adoption counts the viewer's organization.
  - Models and controls' *Every agent seen* panel shows to whole-organization viewers only.
- **Data sources** is for dashboard administrators only, in the menu and on the start page.
- **Headline figures open their lists**: the agent inventory count, and the Ad hoc pages' figures.

### Fixed
- **User usage timed out after 120 seconds with 210,000 people.** It now reads one grouped total. The page takes
  3.6 s the first time on 160 million interactions, under a second when cached, and 5.5 s for a month the first time.
- **Agent usage failed with "Cannot insert the value NULL into column InventoryAgentId"** on agents the inventory
  does not list. It now takes about a second.
- Agent detail's *last 7 days* counted everyone's use, whatever team was chosen. It now counts the team's.

### Known limits
- The Microsoft groups loader was tested with its pure functions and the nightly plan. It was not tested against a
  live tenant: Graph's member paging, a 429 and a refused permission were not exercised.
- `-RedirectFrom` was not run on IIS on this PC. Check `/AIDashboard/agents?d=30` opens `/AIInsights/agents?d=30`
  after installing.
- The rule of who sees what was checked on a test database with a scoped viewer (46 agents to 14, 7 owners to 1).
  It was not tested with the client's org chart.
- The label list on Compliance › Access to labeled content still lists the names (not counts) of labels read anywhere
  in the organization. Stories and whole-organization digests set by an administrator are unchanged.

## [3.8.2] - 2026-12-02

The nightly no longer fails when its refresh steps deadlock with another session. Twice in a row, the dashboard
rollups step was chosen as a deadlock victim, and the night ended with exit code 1. That left the derived tables owed
until the step was run again by hand.

**Install over 3.8.1** (the change bundle runs from v3.8.1). Invoke-CopilotAuditBackfill.ps1.txt, put up on 3.8.1, is
the same script, so a server that took it already has the main change.
1. The bundle updates `Invoke-CopilotAuditBackfill.ps1` on the job server where it is split.
2. Optional: run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, with `-Database` and
   `-TrustServerCertificate` as your server needs. It replaces one procedure to drop a warning. There are no table
   changes, and it rebuilds nothing.

Nothing changes in the dashboard, the Workbench or the worker.

### Fixed
- **The nightly failed with "was deadlocked on lock | communication buffer resources with another process".** Each
  refresh step now runs at a high deadlock priority, so another session gives way first. The steps are flatten, the
  license, agent and activity shreds, sessions, bi and the dashboard rollups. When a step is still chosen as the
  victim, it is run again: up to three tries, 60 and then 120 seconds apart. The log says so in a WARN line: "Deadlocked
  with another session (try 1 of 3)". SQL Server rolls back the victim's work, so running it again is safe. Any other
  error still stops the run at once, as before.
  - On a server still on 3.8.1, recover in SSMS.
    1. Run `EXEC dash.usp_RefreshDashboard @SinceUtc = '<the date in the log's "Refreshing the dashboard rollups
       from" line>';`.
    2. Then mark the loads refreshed (`UPDATE audit.CopilotLoad SET DerivedRefreshedUtc = SYSUTCDATETIME() WHERE
       MergedUtc IS NOT NULL AND DerivedRefreshedUtc IS NULL;`, and the same for `audit.CopilotCsvImport` where
       `RowsAdded > 0`).
- **A "maximum key length is 900 bytes" warning in the bi step.** The one-time restatement of blocked resources keyed
  its work table on a record ID 450 characters wide plus the element number (902 bytes). It is now 440 wide, like the
  table it reads, so the key fits. Record IDs are GUIDs, so nothing failed. Only the warning goes.

### Known limits
- The retry was tested by forcing a real deadlock on a local SQL Server. It was not tested against the client's other session, which the deadlock graph would name, since reading the graph
  needs VIEW SERVER STATE. If that session deadlocks on every try, the night still fails after the third.

## [3.8.1] - 2026-12-01

The seat read stays quick with the Copilot Studio groups, and every Copilot Studio figure says in full what it
counts. Once the two Copilot Studio groups were read, the seat read's last step took minutes and the page that
started it was cut off before it finished; it now takes under a second.

**Install over 3.8.0** (the change bundle runs from v3.8.0; it holds the two fixes put up on 3.8.0, so installing it
over them changes nothing): build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md), to every web server. Nothing
changes in a database or on the job server.

### Fixed
- **The seat read was slow, then cut off, once larger groups were read.** Its last step, which records the day's seats
  per line of business, counted each line of business's active seat holders by joining every group membership row
  to the seat groups on either key at once: SQL Server scanned the whole membership table for each line of business,
  so the step grew with every membership row. With the Copilot Studio groups read too it took about five minutes, and
  a read started on the page failed with "Operation cancelled by user" (SeatMonths.RecordDayAsync). The active
  holders are now found once and each line of business's members looked up by its group's key: 0.4 seconds instead of
  303 on a test the size of the client's (14 lines of business of 7,000, 20,000 seat holders, 100,000 Copilot Studio
  memberships), with the same counts.

### Changed
- **Detailed help on the Copilot Studio card and its people list.** The information icons say what Studio makers,
  active makers, active consumers and partly provisioned count and how to read them (a group given to almost everyone
  makes partly provisioned close to the whole line of business), with icons on the employee type table's columns and
  on each note under the figures: building without being a maker (most likely the default environment or the agent
  builder inside Microsoft 365 Copilot), makers not building, in both groups with no environment, and with an
  environment but not both groups.

### Known limits
- The seat read's timing was measured on a test database of the client's size, not on the client's server (where a
  read took about two minutes after the fix was applied by hand).

## [3.8.0] - 2026-12-01

Copilot Studio counted the way the business asked: makers, active makers, active consumers and the partly
provisioned, kept apart, for everyone in a line of business, not one "access" figure. A maker is a person with a
Copilot Studio personal (developer) environment, from the list the platform team keeps, read each night from SharePoint
or uploaded; until that list is loaded, a person in both the Copilot Studio license and access groups. Each figure
splits by employee type, so "employees using Copilot Studio" is one click.

**Install over 3.7.7** (the change bundle runs from v3.7.5, as 3.7.7's did, and holds 3.7.6 and 3.7.7):
1. On the job server, where the bundle is split, run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard`
   once (with `-Database`, `-LicenseDatabase`, `-ActivityDatabase` and `-TrustServerCertificate` as before). It adds
   two tables for the personal environments list (`dash.StudioEnvironment`, `dash.StudioEnvironmentLoad`) and, from
   3.7.7, replaces procedures. No table is changed, nothing rebuilt.
2. In SSMS on the Workbench database, run `governance\src\Governance.Database\Scripts\070-seats.sql` (as for
   3.7.0): it allows the two Copilot Studio seat group purposes.
3. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md).
4. Workbench settings › Seat groups: add the Copilot Studio license group (purpose *Copilot Studio license*) and the
   Copilot Studio access group (purpose *Copilot Studio access*); the next seat read reads their members. Then load
   the personal environments list: upload its CSV export under *Copilot Studio personal environments*, or have the
   nightly run read it (below).
5. To read the list each night: a SharePoint administrator grants the agent workbook's app read on the list's site
   (`Grant-PnPAzureADAppSitePermission -AppId <app> -DisplayName <name> -Site <site url> -Permissions Read`, unless
   it has Sites.Read.All), and `copilot-audit.settings.psd1` gets `StudioEnvironmentSiteUrl = '<site url>'` and
   `StudioEnvironmentList = '<list name>'`. The step is optional: a failure is recorded and the night goes on.

### Changed
- **Copilot Studio on a line of business's seats page, in four parts.** *Studio makers* (a personal environment, or
  both Copilot Studio groups until the list is loaded), *Active makers* (built in Copilot Studio in the period),
  *Active consumers* (used an agent built in Copilot Studio in the period: an agent shared with a wider population
  counts its users here, not as makers) and *Partly provisioned* (one group of the two), with *building without
  being a maker*, *makers not building*, *in both groups, no environment* and *with an environment, not both groups*
  under them. Everyone in the line of business's tracking group is counted, seat or not; 3.7.7 counted seat holders
  and called every one of them "has access". The period is 4, 13 or 26 whole Saturday-to-Friday weeks to the last
  finished Friday, the way the dashboard's weekly figures are.
- **Each figure by employee type**, as the directory writes it (`bi.DimUser.EmployeeType`), and an employee type filter
  on the people list and its CSV.

### Added
- **The Copilot Studio personal environments list** (`dash.StudioEnvironment`): read each night from SharePoint by
  `tools\Import-StudioEnvironments.ps1` (an optional step, as the agent workbook's app unless it has its own, the
  delete guard `StudioEnvironmentMaxDropPercent`), or uploaded as the list's CSV export on Seat groups. Columns are
  found by their display names (Title, Request Status, Environment ID, Attestation, Created). Each load replaces the
  list whole and is recorded; an upload is in the Workbench's audit trail.
- **Seat group purposes Copilot Studio license and Copilot Studio access** (Seat groups). Their members are read with
  the other seat groups.

### Known limits
- The right to use an agent is given by sharing it, not by a group: consumers are counted by use only. An agent not
  built in Copilot Studio (published from the agent store, for example) does not count as Copilot Studio use.
- The nightly read of the list was tested with the list's rows and a test database, not against SharePoint; the upload
  was tested through the page with a list export.
- Checked on test data (a line of business of 300 people, two Copilot Studio groups, a list of 19; every figure
  recomputed in SQL) and timed at 160 million interactions (20,000 people: 0.9 s cold); not on the client's data.

## [3.7.7] - 2026-12-01

Copilot Studio by line of business, a reload of a few hours, and a refresh that a record sent twice can no longer
stop. Each line of business's seats page now says how many seat holders have Copilot Studio (the seat includes it),
how many built in it over the last 4, 13 or 26 weeks, how many build regularly and how many ever created an agent,
with the people behind each figure. A reload can now end at a date, to search one bad stretch again. And a record
Purview sends again days later is no longer stored twice, which had stopped the refresh after a long reload.

**Install over 3.7.5** (the change bundle runs from v3.7.5, and holds 3.7.6 too):
1. On the job server, where the bundle is split, run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once,
   with the same `-Database`, `-LicenseDatabase`, `-ActivityDatabase` and `-TrustServerCertificate` as for 3.7.5. It
   replaces procedures only (the load merge, the flatten, the license, agent and activity shredders); no table
   changes, and it rebuilds nothing. The CSV import's procedure is replaced by the next import.
2. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md).
3. If a refresh stopped at *Flattening records* on a duplicate, run `tools\Fix-DuplicateRecords.sql` in SSMS (first as
   it is, then with `@Remove = 1`) and the nightly run once by hand.

### Added
- **Copilot Studio on each line of business's seats page.** Four figures: *Have access* (the seat holders: the
  Microsoft 365 Copilot seat includes the right to build agents for Microsoft 365 Copilot in Copilot Studio; the
  tenant's own Copilot Studio settings are not read), *Built in the period* (a building action: creating, changing,
  publishing, sharing or deleting an agent or its parts, from Copilot Studio's own audit records), *Build regularly*
  (in at least half the weeks of the period) and *Built an agent* (created one, at any time in the records held). The
  period is 4, 13 or 26 weeks counted back from today. Each figure opens the people behind it
  (`/workbench/Registry/Seats/{id}/Studio`), with search, sorting and a CSV; the same people who open the line of
  business see it. Chatting with an agent and administrators' actions on agents are not counted as building.
- **Check-LoadProgress.sql** (`tools\`): what a running load or reload is doing, read only, in SSMS: whether a merge is
  running, the latest loads and refreshes, and with VIEW SERVER PERFORMANCE STATE the statement running now and tempdb.
- **A reload can end at a date.** `Invoke-CopilotPipeline.ps1 -ReloadFromUtc <date> -ReloadToUtc <date>` searches
  Purview again for that stretch only (the Copilot interactions step's `-EndDate`), for hours a search Microsoft
  marked failed loaded short. The reports are still rebuilt from `-ReloadFromUtc` on, and the next nightly run carries
  on from where the data already reaches. `-ReloadToUtc` alone, or not after `-ReloadFromUtc`, is refused.

### Fixed
- **A record Purview sends twice no longer stops the refresh.** Purview can send a record again with a later creation
  time, days after the first copy (seen 2 to 4 days apart). A load looked for records already stored within a day of
  its range, so it stored such a copy again, and the next refresh over both copies stopped at *Flattening records*
  ("The MERGE statement attempted to UPDATE or DELETE the same row more than once"). A nightly run never covered both
  copies, so it showed only when a reload from a date did.
  - A load and a CSV import now look 7 days either side of their range (a few more row groups read each night).
  - The flatten, the license and agent event shredders and the activity shredder keep one row per record, the latest
    copy, so a copy further apart is counted once and stops nothing.
  - `tools\Fix-DuplicateRecords.sql` lists the records already stored twice and removes the extra copies.
- **The license lookup no longer fails on one account answered twice.** *Copilot licenses from Graph* stopped with
  "Violation of PRIMARY KEY constraint 'PK_UserLicenseSku'" when two entries of its list (a sign-in and the account's
  object ID, or two sign-ins of one account) came back from Graph as the same account: its licenses were added twice.
  Each account is now recorded once. The run stopped before its Copilot interactions step, so nothing else was
  loaded that night; rerun it after installing.

### Known limits
- Not tried on the client's data: the Copilot Studio figures were checked on test data (a line of business of 13
  seat holders against the Copilot Studio records of a test database, every figure recomputed in SQL), the reload's
  end date by the pipeline's plan tests, and the duplicate fix by the SQL integration tests and a seeded database.
- Copilot Studio figures need Copilot Studio's records in Copilot Insights (they come with the license events load).
  Without them the card says so. Agents built with the agent builder inside Microsoft 365 Copilot are counted only
  where Microsoft writes the same Copilot Studio records for them.
- A copy Purview sends more than 7 days after the first is still stored twice; it is then counted once and stops
  nothing, and `tools\Fix-DuplicateRecords.sql` removes it.

## [3.7.6] - 2026-11-30

Duplicate review says which tracking group to keep. For each person counted by two or more lines of business, the
page now recommends the group their L2 or L3 leader belongs to, from the same check the Hierarchy audit makes.

**Install over 3.7.5** (the change bundle runs from v3.7.5): build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md).
Nothing in the database changes; no installer run is needed.

### Added
- **Duplicate review recommends the group to keep.** For someone in two or more tracking groups, a *Recommended
  group* column (and CSV column) names the group whose expected leader on Hierarchy mapping is at that level in their
  manager chain, as the Hierarchy audit checks it (its PASS); the deeper level wins when an L2 and an L3 group both
  match. With none matching it names the group the audit suggests (*Move to*), or says *Decide by hand* (two groups
  match at the same level, or none) or *Not yet* (a new hire, or a manager chain missing). A recommendation only:
  nothing changes a group or a license. Certified months show the list as frozen, without recommendations.

### Known limits
- Not tried on the client's seats and directory: the rule is tested on its own (each case), and the page on a demo.
- The first visit runs the hierarchy audit when it is not already cached (as long as opening the Hierarchy audit);
  the result is kept five minutes, shared with that page.

## [3.7.5] - 2026-11-30

Security alerts that mean a security event, and the other users' domains tidied. A resource now counts as blocked
only when a Purview policy blocked it, not when it merely failed to load, and the weekly report's Security Alerts
count one per flag (jailbreak, prompt injection, policy block), the way a count of Purview's own rows does. In the
directory, an account in another domain is linked to the same person's account in the users' domain, and an account
with no twin is loaded only for a Copilot user.

**Install over 3.7.4** (the change bundle runs from v3.7.4):
1. Where the bundle is split, run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-Database`
   and `-TrustServerCertificate` as your server needs). It replaces four procedures in the Copilot database and adds one;
   no table changes, and it rebuilds nothing.
2. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md).
3. The next nightly run restates the records counted under the old rule once (in its bi step, a few minutes), and its
   dashboard refresh then rolls up every day once (as long as a full refresh, about 15 minutes at 160 million).
   Refresh the Power BI model in full once after that night: earlier days' blocked counts change.
4. *Load the directory now* on Admin › Directory quality. Fix-DirectoryTwins-3.7.4.txt, on the 3.7.4 release, is the
   first half of the directory change; the bundle's file replaces it.

### Changed
- **Blocked resources: a Purview policy outcome only.** A resource Copilot read counts as blocked when its record's
  PolicyDetails carry an outcome other than None. Before, a resource whose Status was not Success counted too: it
  failed to load (moved, deleted, no longer shared), and no policy stopped it. Security signals, Flagged interactions, Compliance, the daily alert, the weekly
  report and the bi views follow. The audit tables, bi and the dashboard rollups are restated once for the records
  loaded before (bi.usp_ApplyBlockedRule, called by the bi refresh; the setting BlockedResourceRule records it).
- **Weekly report: Security Alerts count one per flag**: jailbreak attempts plus prompt injections plus policy blocks,
  each an interaction with that flag, so an interaction with two flags counts two. Before, each interaction counted
  once whatever its flags. The definitions in the email, its text version and the workbook say so.
- **Twins**: each account of an other users' domain is linked to the same person's account in the users' domain
  (same sAMAccountName, else CN). A chain that reaches an account there with no mail goes on through its twin; a
  person there takes the manager, title, department and the rest their own account lacks from their twin.
- **Accounts with no twin are loaded only for Copilot users**: in the Copilot audit data (bi.DimUser) or with a
  Copilot license (audit.CopilotLicense). The others still carry chains (as any account without a key does) but are
  not loaded. With neither table filled yet, every account with mail is loaded, and the log says so.
- The load's log counts the twins linked and the accounts left out.
- **Directory quality**: the four directory fields sit in even columns, each with its information icon.

### Added
- **Search Purview again from a date: `-ReloadFromUtc`.** `.\Invoke-CopilotPipeline.ps1 -ReloadFromUtc 2026-09-01`
  runs the nightly run once with its Copilot interactions load starting at that date instead of 48 hours back (the
  lookback stops at 168 hours), to add records a failed search or an outage left out weeks ago. Records already loaded
  are counted and skipped, never doubled; the reports are rebuilt from that date. By hand, outside the nightly window:
  months take hours. Also on `Invoke-CopilotAuditBackfill.ps1 -Incremental`.
- **Reconciliation scripts** (on the 3.7.4 release as troubleshooting assets): read-only queries and a PowerShell
  counter that compare the weekly report's figures with another count of the same week: security alerts under each
  rule, actions per app, the people in both columns, and each stage from Purview to the reports.

### Known limits
- Another count of Purview's rows can still differ: the weekly report counts each audit record once, cuts weeks in the
  reporting time zone, and places a person by the license they held when they used Copilot.
- Not tested on the client's data: the restatement is covered by the SQL integration tests and the demo databases.
- Not tested against the real two domains: the rules are covered by script tests without AD, and the Copilot-user
  read by a run against a demo database.
- A Copilot user with no twin keeps what their own account has: often no title or department.
## [3.7.4] - 2026-11-29

The user directory across several domains: where some people's accounts sit in another domain than the users' domain,
signing in on premises with an ID of their own and to Microsoft 365 with their mail address, the nightly load now
reads that domain too and keys them by mail, so they are in the directory, the org chart and every report. The
hierarchy audit also asks on-premises AD and Entra ID about anyone whose chain stops short of a known level.

**Install over 3.7.3** (the change bundle runs from v3.7.3): the bundle updates the job server's scripts
(`tools\Export-UsersWithHierarchy-ToSql.ps1`, `Invoke-CopilotPipeline.ps1`) where it is split; build and deploy the
dashboard (docs\BUILD-FROM-SOURCE.md). Nothing changes in the Workbench
database; nothing needs to run in the Copilot database (the new setting is written the first time it is saved, and
`Install-CopilotAudit.ps1` adds its description on the next install). Then name the other domains on Admin › Directory
quality › *Other users' domains* and press *Load the directory now*.

### Added
- **Other users' domains** (Admin › Directory quality, or `OtherDomains` in copilot-audit.settings.psd1, which the
  page overrides): more domains the nightly directory load reads after the users' domain. Their people are keyed by
  mail, the Microsoft 365 sign-in, with only those with mail loaded, of every employee type unless
  `OtherDomainEmployeeTypes` names some; someone in the users' domain with the same key wins; a manager in any of the
  domains joins the chain. One of them may be the domain the job server is in. A domain that cannot be read stops the
  load, and the directory keeps the last one. The load's log counts, per run, the people each other domain added.

### Fixed
- **Holders whose chain stopped at someone outside the directory stayed missing data**: on-premises AD and Entra ID
  were asked only about holders with no chain at all. Now anyone whose chain reaches no known level is looked up.

### Changed
- Change bundles leave out the Workbench's tests and demo seeder, as they leave out the other tests.
- Examples and tests use placeholder names only.

### Known limits
- Not tested against a real directory with two domains: the load's rules (keys, chains across domains, filters,
  duplicates) are covered by script tests without AD.
- The role groups and the weekly report's two groups are still read from the users' domain only: a member whose
  account is in another domain is not counted there.
- Disabled accounts with mail in another domain are loaded too, as disabled accounts are in the users' domain: they
  attribute past Copilot use, and are not counted as People in the directory.
## [3.7.3] - 2026-11-29

The hierarchy audit's *Missing Data* drilled down, and fewer people in it: every holder says where their manager chain
breaks and what each source said, and holders the nightly directory misses are placed through on-premises AD (now
matched by sign-in, mail or proxy address) or, last, Entra ID's manager chain, the one Teams shows.

**Install over 3.7.2** (the change bundle runs from v3.7.2): build and deploy the dashboard
(docs\BUILD-FROM-SOURCE.md). Nothing changes in either database or on the job server. Entra ID is read with the
Workbench's existing app and certificate on the web servers; it needs the Microsoft Graph application permission
User.Read.All (without it, the page says Entra ID refused, and nothing else changes).

### Added
- **Why each holder is missing data**: *REVIEW - Missing Data* gives each row the reason, and counts that filter the
  list, in three steps. (1) Copilot Insights' directory: not in it, no manager, manager not in it, chain not reaching
  the top, nobody at the expected level. (2) On-premises AD: not readable, not found, no manager, manager not in the
  directory; with each person's AD domain and employeeType, and a table of them by domain and type, which shows a
  domain or employee type the nightly directory load (`-TargetDomain`, `EmployeeTypes`) leaves out. (3) Entra ID. Each
  reason says how to fix it. The CSV has the same columns.
- **Entra ID places holders the directory and AD cannot**: their whole manager chain in one Microsoft Graph call
  (`$expand=manager($levels=max)`), placed under the first manager the directory knows. Answers are kept six hours on
  each web server.

### Changed
- **On-premises AD is searched by sign-in, mail and SMTP proxy address**: a person whose Entra ID sign-in is not
  their on-premises userPrincipalName is now found, and placed by their on-premises sign-in when the directory knows it.

### Known limits
- Not tested against a real AD or Entra ID (none on the test machine): the Graph call and the LDAP filter are
  covered by contract and unit tests of their parsing and rules only.
- Entra ID is asked one person at a time, eight at once; thousands of holders missing data take a while on the
  first visit (then six hours from memory).
- Most missing data comes from the directory load's employee types, not from AD: the load reads only the codes in
  `EmployeeTypes` (EMP and NONW by default), so accounts of any other type (OTHER, or none) are not in the directory.
  Add the codes to `EmployeeTypes` in copilot-audit.settings.psd1 (`@()` loads every type) and *Load the directory
  now*. Check-DirectoryEmployeeTypes.txt (on the 3.7.2 release) counts the accounts by type.
## [3.7.2] - 2026-11-28

Seat findings that say what is true: a shortage is raised only when the seats held need more than were bought,
reservations above the seats bought become a note, and people in two tracking groups are listed on Duplicate review
only, not also as findings.

**Install over 3.7.1** (the change bundle runs from v3.7.1): build and deploy the dashboard
(docs\BUILD-FROM-SOURCE.md). Nothing changes in either database or on the job server. The findings change at the next
seat read (*Read seats now*, or the 08:00 read).

### Changed
- **Seats held, not reserved, decide a shortage**: *Copilot seat reservations exceed the seats purchased* (HIGH)
  compared reservations plus the buffer with the seats bought, and was raised while hundreds of seats were free. Now a
  HIGH finding, with a notice, is raised only when the seats held plus the operational buffer exceed the seats bought.
  Reservations plus the buffer above the seats bought is a LOW note, without a notice, giving the seats held and free.
  The old finding closes at the next seat read.
- **People in more than one LOB tracking group** are no longer raised as findings (each one showed as an object ID):
  they are listed on *Duplicate review*. The open ones close at the next seat read.

### Fixed
- **Object IDs in place of names**: a seat finding about someone the Workbench has no name for now shows their
  sign-in from the license read before the object ID.

### Known limits
- Someone in a tracking group with no license and no record in the Workbench still shows as an object ID (no name
  is read for them).
## [3.7.1] - 2026-11-28

Fixes from the first days on 3.7.0: the hierarchy audit no longer calls long-standing employees new hires (holders the
nightly directory has no manager for are looked up in on-premises AD), the Exception and New hire reports are
highlighted as themselves in the menu, seat findings stay current at every read and say plainly what they compare,
and two smaller layout and help fixes.

**Install over 3.7.0** (the change bundle runs from v3.7.0): in SSMS on the Workbench database, run `070-seats.sql`
again (one new setting, Seats.AdHireDateAttribute; nothing dropped or renamed); then build and deploy the dashboard
(docs\BUILD-FROM-SOURCE.md). Nothing changes in the Copilot Insights database or on the job server.

### Fixed
- **New hires that were not**: a holder whose record in the nightly directory had no manager and no hierarchy was
  counted a new hire, whatever their start date (an account from 2014 among them). Such holders are now looked up in
  on-premises AD from the web server, through the Global Catalog: the AD manager gives their chain, the account's
  creation date (or the attribute named in the new setting **Seats.AdHireDateAttribute**) the hire date, and the AD
  display name the name. A holder is a new hire only by that date; a blank record with an old account and no AD
  manager is *Missing data*. The Hierarchy audit says how many blank records AD filled.
- **Exception report highlighted Detailed audit in the menu**: Exception report and New hire report now have their own
  addresses (/workbench/Reports/SeatAudit/Exceptions and /NewHires); the old links keep working.
- **Seat findings kept old words**: a finding seen again had only its figures refreshed, so its details kept an old
  reservation (a "reservation of 0") or an old total. Every read now rewrites the title, details, severity and
  figures of a finding still open.
- **Seat findings said "Approved" and "Read back"** for figures that are neither. Finding cards now read *Expected*
  and *Found*; reservations over the seats bought read "18,640 bought" against "reserved + buffer = total", and a line
  over its reservation "reserved" against "held".
- **Periods form on two lines**: From and To sit on one line on Reservation summary.
- **Inactive**: the column's help on Copilot seats names its period, Seats.InactiveDays, and where to change it (Seat
  groups).

### Known limits
- The AD lookup could not be tested here (no Active Directory on the test machine); it is covered by unit tests of
  the chain and new-hire rules only. Without AD, or when the web site's account cannot read the Global Catalog, the
  audit works as before for those holders and marks them *Missing data*, not new hires.
- The rule behind *Copilot seat reservations exceed the seats purchased* is unchanged: it compares reservations plus
  the buffer with the seats bought, not the seats held.
## [3.7.0] - 2026-11-28

Copilot seats month by month, from 1 December 2026: the site reads the seats every day at 08:00, each month shows
every line of business's peak, low, average and month-end seats, charges the larger of the peak and the reservation,
adds up the overage over the period, reconciles with the bill, and is certified (frozen) by the Platform Owner or
FinOps. Reports are read by period, then month. The Workbench's section is now **Copilot Seat Management**, before
Admin, with its own color and a figure in the daily brief; the Governance section is now **AI apps and controls**.
Also: the inactive count corrected, column lines and sorting on every Workbench table, central-cost lines of business,
findings counted where they belong, the business owner one click away.

**Install over 3.6.3** (the change bundle runs from v3.6.3): in SSMS on the Workbench database, run
`070-seats.sql`, then `900-grants.sql` (new tables, two settings, one column, the first period and the web site's
deletes; nothing dropped or renamed); then build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md). Nothing changes
in the Copilot Insights database or on the job server. The first daily read runs at 08:00 Eastern after the install.

### Added
- **Daily seat read on the web site** (Seats.DailyReadTime, 08:00 in Calendar.TimeZone): one web server reads under a
  database lock; a failed read is tried again an hour later. Every read records the day (intg.SeatDay) from
  Seats.TrackingStart (2026-12-01).
- **Monthly figures and charge**: peak, low, average, month-end seats, days measured and missing; the charge is the
  larger of the peak and the reservation at Seats.RatePerSeatMonth; overage; cumulative overage over the period;
  reconciliation with the licenses bought (charged, central cost, No LOB, the rest).
- **Periods** (core.SeatPeriod): named runs of whole months that never overlap, the first December 2026 (Period 1),
  edited on Reservation summary by the Platform Owner or FinOps. Reservation summary picks a period, then the whole
  period or a month; the cumulative overage restarts with each period.
- **Certify a month** (Platform Owner or FinOps, after it ends; a reason when days are missing): its figures, the
  hierarchy audit and Duplicate review are frozen (core.SeatMonth, core.SeatMonthCertification). A later reservation
  change inside it becomes an adjustment in the next open month (core.SeatAdjustment). The Platform Owner can reopen
  it with a reason. The Hierarchy audit and Duplicate review offer certified months in a drop-down.
- **Central cost** on a line of business (for example Executive Leadership, people licensed by exception): its own
  row, charged to nobody, counted in the reconciliation; audited only when its tracking group has an expected leader.
- **Daily brief**: *Copilot seats charged* this month, lines over their reservation and the overage, days measured,
  for those who open the seat reports.
- **Business owner** column with *Change* on Copilot seats and Lines of business; *Edit its tracking group* and *Set
  the reservation* straight from a line of business.
- **Sorting** by clicking a heading on every seat table (short tables in the page, paged lists across all pages on the
  server) and **column lines** on every Workbench table, headings aligned with their figures.

### Changed
- **Names**: the Workbench's menu section *Copilot seats by line of business* is now **Copilot Seat Management**,
  placed before Admin, with its own color (copper). The section *Governance* is now **AI apps and controls** (same
  pages and addresses, same grant). The Workbench roles show as **Seat management**, **Seat management operator** and
  **Seat management auditor**; their stored codes (Governance, GovernanceOperator, GovernanceAuditor) are kept, so
  every grant keeps working.
- **Multiple groups is now Duplicate review** (same address).
- **New hires** in the hierarchy audit: hired within Seats.NewHireDays, or manager and hierarchy both blank with no
  hire date saying otherwise (the workbook's rule); blank with an old hire date is Missing data. A group with the same
  leader as the current one is never suggested as the alternative.
- **No LOB counts only its own findings**; other seat findings tied to no line of business are counted apart as
  tenant-wide and open Seat findings (Drift and findings), now open with seats only.
- With seats only, the money page is Reservation summary; Seat chargeback stays for the whole Workbench.

### Fixed
- **Inactive counted nearly every seat holder**: activity was matched only through the Workbench's own record of the
  person, which most holders do not have. It now uses the sign-in the license read records, as the holder lists do.
- **3.6.3's reservation Delete needed a permission** the web site's database role did not have (900-grants.sql).
- **Headings over the wrong figures** on the seat tables; 3.6.3's seat reports passed a style where the sort key goes.
- **Month drop-downs did not submit** (the content security policy blocks inline scripts); Seat chargeback's too.

### Known limits
- Tested on this PC with a 300-holder population and simulated November days; not with the client's 18,000 holders,
  three web servers, or a real daily read against Microsoft Graph (its timing and lock were tested).
- Days before the install cannot be rebuilt: December starts on the day of the first read.
- No notice is sent when a daily read fails or a month is ready to certify (notices need the worker's outbox).
- Not measured: duplicate employee IDs, manager or organization changes (no history kept).

## [3.6.3] - 2026-11-28

Copilot seat reports for each line of business: a reservation summary with its costs, a tracking group and manager
hierarchy audit (executive summary, exception report, new hire report, detailed audit and the mapping it checks),
and the people licensed or counted through more than one group. Reservations are the Platform Owner's alone and can
be corrected or deleted; a line of business's people can be changed after it is added; every Workbench list pages.

**Install over 3.6.2** (the change bundle runs from v3.6.2): deploy the Workbench database scripts (two new columns on
core.SeatGroup, one new setting; nothing dropped or renamed), then build and deploy the dashboard
(docs\BUILD-FROM-SOURCE.md). Nothing changes in the Copilot Insights database or on the job server.

### Added
- **Reservation summary** (Copilot seats by line of business › Reservation summary): each line of business's
  reserved, allocated and remaining licenses, over or under the reservation, monthly reserved cost, 12-month
  forecast, monthly actual cost (the reservation, or the seats held when more; red over, green under, yellow even),
  monthly overage with a bar, and annual actual cost, at Seats.RatePerSeatMonth, with a total row and CSV.
- **Tracking group and manager hierarchy audit.** *Hierarchy mapping* names, for each tracking group, the leader its
  members report up to and that leader's level under the top of the organization (Platform Owner). Each Copilot seat
  holder's manager chain is read from Copilot Insights' AD directory: PASS when the person at that level is the
  expected leader; otherwise a REVIEW reason (possible incorrect tracking group, with the likely right group and
  leader; expected leader at a different level; hierarchy mismatch; unknown tracking group; missing data). Holders
  hired within Seats.NewHireDays (new setting, 90) are NEW HIRE and not checked. Pages: *Hierarchy audit* (executive
  summary: metrics with definitions, a reconciliation difference that must be zero, exception hotspots, results by
  group), *Exception report*, *New hire report* and *Detailed audit*, each paged with CSV. It never changes a group
  or a license.
- **Multiple groups**: people in two or more tracking groups (counted by more than one line of business), and people
  licensed through more than one group, or a group and directly.
- **Correct or delete a reservation figure.** Each figure in a line of business's reservation history has *Edit*
  (seats, start date, source) and *Delete*; the figures around it follow. Every change is in the audit trail and the
  table's version history.
- **People for this line of business** on its seats page: change or clear the business owner, add or end seat admins.

### Changed
- **Reservations: the Platform Owner alone** sets, corrects and deletes them (before: the Platform Owner or FinOps).
- **Holder lists page**: People in the tracking group (four lists) and Seats no LOB claims show 50 a page, sorted by
  sign-in, with a CSV of the whole list on show. Names come from Copilot Insights' AD directory (by sign-in, else by
  object ID) for people the Workbench has not recorded; before, they showed as *Unknown person*.
- **Sync and freshness with seats only** shows only the Copilot seats card.
- The seat reports and the mapping open to auditors, central roles, Copilot Insights administrators and the
  Platform Owner (Policies.SeatReports).

### Fixed
- **Read seats now answered HTTP 429.** The limit of two runs every five minutes counted every visit to the page the
  buttons post to, for everyone on the web server together. It now counts only runs, for each person, and the 429
  page says to wait.
- **Every Workbench list stayed on its first page.** Razor Pages keeps the name *page* for the page's own route, so
  the bound page number never saw `?page=`; it is now read from the query string.

### Known limits
- Tested on this PC with a 300-holder test population over the demo directory; not against the client's 18,000
  holders, AD hierarchy or hire dates.
- The audit's level numbers follow Copilot Insights' top of the organization (Admin); without it every holder is
  *Missing data*.
- Not measured: duplicate employee IDs (the directory load records no employee ID) and manager or organization
  changes (no manager history is kept).
- The Delete button was tried through the database test, not in a browser.

## [3.6.2] - 2026-11-27

*Read seats now* finishes with tens of thousands of license holders. It stopped with *Execution Timeout Expired*
when most holders were in no line of business yet (one line of business set up, 16,000 holders outside it): the
seat read raised and then checked one finding per such person, and one statement ran past the Workbench's 60-second
limit per SQL statement.

**Install over 3.6.1** (the change bundle runs from v3.6.1): build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md).
Nothing changes in either database or on the job server. A `Database:CommandTimeoutSeconds` raised with
Fix-SeatReadTimeout-3.6.1.txt can stay as it is.

### Added
- **Set each line of business's reservation on its page.** With Copilot seats only, *Set the reservation* on a
  line of business's seats page (Copilot seats › the line of business) takes the seats reserved, the date from
  which they apply and the source, for the Platform Owner or FinOps. A new figure ends the one before on the day
  before, so the history and the monthly chargeback keep every figure; the same date corrects it. Before, only
  FinOps could record a first figure, and later changes needed the request journey, which is closed with seats only.

### Fixed
- **A seat group's line of business was dropped without a word** when its purpose was not *LOB tracking group*
  (the form started on *License group*). The save now says so, and a new group starts on *LOB tracking group*.
- **Findings recorded in bulk.** Findings that send no notice (a holder in no line of business, in two, with a
  license error, and the like) are raised and refreshed in three statements, whatever their number, and findings
  that went away are closed against an indexed list instead of a `NOT IN` over the whole list, which SQL Server
  compared row by row. 30,000 findings raised, refreshed and closed in about 5 seconds on a test server.
- **Copilot activity written in one statement** instead of one per person.
- **A failed run says where its error is**: the worker's log, or, for a run started on the page, the Windows
  Application log of the web server that ran it. It said "the worker log" even where there is no worker.

### Known limits
- Tested on this PC's SQL Server; not yet against the client's 18,000 holders.

## [3.6.1] - 2026-11-27

Two fixes for tracking Copilot seats per line of business without a worker or a platform operator. The Platform
Owner and Copilot Insights administrators can press *Read seats now* themselves, and every person picker searches
everyone in Active Directory in the open, under the list.

**Install over 3.6.0** (the change bundle runs from v3.6.0): build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md).
Nothing changes in either database, the worker or the job server.

### Changed
- **The Platform Owner and administrators read the seats.** With the Workbench set to Copilot seats only, *Read seats
  now* on Sync and freshness (`/workbench/Operations/Sync`) takes the platform operator, the Platform Owner or a
  Copilot Insights administrator, and the menu shows the page to them. Before, only the platform operator could, and
  nobody may give themselves a role, so a site with no worker had nobody to read the seats. With the whole
  Workbench, only the platform operator runs it, as before.
- **Search everyone in Active Directory, without a button first.** Under every person picker, *Or search everyone in
  Active Directory* is open: type two letters of a name or sign-in and choose the person. The list above it holds
  only the people the Workbench has recorded, which is why it looked short.

### Known limits
- The search finds the people Copilot Insights' nightly directory load has read from AD: a directory not loaded
  yet (Admin › Directory quality) finds nobody.
- Tested on this PC's SQL Server and site only.

## [3.6.0] - 2026-11-27

The Workbench cut down to tracking Copilot license holders per line of business. Its menu has one section, *Copilot
seats by line of business*: Copilot seats, Lines of business, Seat chargeback, Seat groups, Workbench roles, Settings,
Sync and freshness. Requests, approvals, workloads, envelopes, recertification and every other governance page are
closed, and the worker runs only the jobs the seats need. Nothing is deleted: one setting brings the whole Workbench
back with its data.

**Install over 3.5.2** (the change bundle runs from v3.5.2): rerun the Workbench database scripts
(`Deploy-Database.ps1`, or `200-seed-reference.sql` in SSMS on `CopilotGovernance`), which add the setting as *Copilot
seats only*; build and deploy the dashboard and the worker (docs\BUILD-FROM-SOURCE.md) and restart the worker service.
No table changes; nothing changes on the job server.

### Changed
- **Copilot seats only, by default.** Workbench settings › Settings › *What the Workbench is used for* (`Workbench.Scope`):
  *Copilot seats per line of business only* (`SEATS`) or *The whole governance Workbench* (`FULL`). With seats only,
  every other Workbench address opens Copilot seats (a form post to one answers 404), the pages leave out links to
  them (*Change reservation*, request numbers, cost centers, envelopes, delegations, attribution, access packages,
  intake), and the Settings page lists only the settings still read. Each page keeps the roles that open it.
- **A line of business is active once added.** With seats only there is no activation checklist; one left in Draft
  from before has an *Activate* button. Funding owners are called lines of business; the form asks for code, name,
  part of and business owner and keeps the finance fields as they are. The roles a line of business gives are LOB
  seat admin only.
- **The worker runs the seat jobs only**: the outbox dispatcher, the directory sync, the seat read and record
  keeping. The SLA timer, entitlement sync, access review import, licensing read, ITSM poller, recertification
  campaigns and digests wait, read again before each turn, so no notice goes out for a closed journey and no job
  needs a permission it was refused (`AccessReview.Read.All`).

### Known limits
- Tested on this PC's SQL Server and site only; not yet on the client's servers.
- Several web servers each keep the setting 30 seconds: after a change, a server may show the old menu for up to
  half a minute.
- Seat reservations are still changed through a seat reservation request, which is closed with seats only: a line
  of business is tracked by its AD group and assigned seats, and its reservation stays as it was recorded.

## [3.5.2] - 2026-11-26

Anyone in the organization can be named in the Workbench. Every person picker (business owner, finance partner,
Platform Owner and the other central roles, LOB roles, delegates, seat admins, product owners, sponsors, purchase
authority) has *Not in the list? Find someone in the directory*: it searches the directory Copilot Insights loads from
AD each night, and the person chosen is added to the Workbench and chosen. Before, the lists held only people who had
opened the Workbench or whom the worker's directory sync had read.

**Install over 3.5.1** (the change bundle runs from v3.5.1): build and deploy the dashboard
(docs\BUILD-FROM-SOURCE.md), and replace `Invoke-CopilotPipeline.ps1` and `tools\Export-UsersWithHierarchy-ToSql.ps1` on
the job server (the bundle carries both). Nothing changes in either database or in any project file; `Program.cs`
does not change.

### Added
- **Find someone in the directory.** Under each person picker: type two letters or more of a name or a sign-in, choose
  from the people found (name, sign-in, job title, department), and they are recorded in the Workbench and chosen.
  Offered to Copilot Insights administrators, central roles and anyone holding a Workbench role; the person is read
  again from the directory on the server, never taken from the page, and each one recorded is in the audit trail.

### Fixed
- **Load the directory now failed** (3.5.1) with "The term 'D:\...\Export-UsersWithHierarchy-ToSql.ps1 D:\...' is not
  recognized": the on-request load took the whole nightly plan as one step, every script's path at once. It now
  runs the directory step alone, then rebuilds the org chart. Replace `Invoke-CopilotPipeline.ps1` on the job server
  (the bundle does) and press the button again.
- **The directory load with one of the dashboard's directory settings empty** stopped with "The property
  'DirectoryDomain' cannot be found" when the domain, the license group or the Chat group on Admin › Directory quality
  was left empty while copilot-audit.settings.psd1 named it. An empty one is now skipped, as intended.
- **The directory task with an ordinary service account.** docs\OPERATIONS.md registered *Copilot audit - directory on
  request* for a gMSA only; it now says how for an account whose password Task Scheduler keeps (the 3.5.1 build guide
  was corrected on the release the same day).
- **The web servers' Workbench settings sample** names `WorkerCertificateSubject` under `Tenant`: without it *Read
  seats now* cannot sign in to Microsoft Graph.

### Known limits
- A person is found by the sign-in Copilot Insights' directory load records (AD's userPrincipalName). Where that is not
  the one they use for Microsoft 365, they are recorded under it until they first open the Workbench or the worker's
  directory sync matches them by object ID.

## [3.5.1] - 2026-11-26

The Workbench's Copilot seats without Microsoft Graph's group permission. Where `GroupMember.Read.All` is refused, the
seat read takes each seat group's members from on-premises Active Directory, in the users' domain already set on
Admin › Directory quality, so each line of business can track its licensed users. While nobody holds the Platform
Owner role, a Copilot Insights administrator names the first one on the page instead of in SQL, and every Workbench
setting is changed on a page. And an administrator can ask for a directory load now, from the dashboard, instead of
waiting for the night.

**Install over 3.5.0** (the change bundle runs from v3.5.0):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once. It adds one view, `dash.WorkbenchDirectory`
   (the users' AD domain, for the Workbench's worker); nothing else changes in the Copilot database.
3. The Workbench database: open `governance\src\Governance.Database\Scripts\070-seats.sql` in SSMS, pick
   `CopilotGovernance`, F5 (or run `Deploy-Database.ps1` again where sqlcmd is installed). It adds
   `core.SeatGroup.AdObjectGuid`, three columns of `intg.SeatGroupReading` and two settings
   (`Seats.GroupMembersFrom`, `Seats.AdDomain`); nothing is removed.
4. Build and deploy the dashboard and the worker (docs\BUILD-FROM-SOURCE.md). `Governance.Infrastructure` adds the
   package `System.DirectoryServices` 10.0.12, which `System.DirectoryServices.AccountManagement` 10.0.12 (already
   used by the dashboard) depends on. `Program.cs` does not change.
5. Where the worker is installed, give its account the two new reads in the Copilot database (SSMS, on that
   database): `GRANT SELECT ON dash.WorkbenchDirectory TO [<worker gMSA>]; GRANT SELECT ON dash.Person (Upn, Sid,
   ObjectId) TO [<worker gMSA>];`
6. On the job server, add the task *Copilot audit - directory on request*: run `tools\Install-CopilotJobServer.ps1`
   again, or register it alone (docs\OPERATIONS.md, *A directory load now*).

### Added
- **Seat groups from on-premises AD.** The seat read finds each seat group by its AD account name, common name or
  display name, reads its direct members in ranges and its users in one paged search (a group of 20,000 is some 35 reads), and matches each to their Entra account
  by the SID Copilot Insights' directory load recorded, then by sign-in name, then by mail. Their counts are the
  same as from Entra. `Seats.GroupMembersFrom` says where members come from: `AUTO` (the default: Graph, and AD for
  on-premises groups when Graph refuses), `AD` or `ENTRA`. The domain is the one on Admin › Directory quality, or
  `Seats.AdDomain`. Each run says where the members came from, and how many matched no Entra account.
- **The first Platform Owner.** While nobody holds the role, a Copilot Insights administrator may name the first
  Platform Owner (themselves included) on Workbench settings › Workbench roles. Before, only the Platform Owner or an
  Entra group sync (Graph's group permission again) could give a central role, so the first one took SQL.
- **Every Workbench setting on a page.** The seat settings (rate per seat, EA anniversary, inactivity days, who pays
  for unclaimed seats, where group members come from and more) are changed on Workbench settings › Seat groups, by a
  Workbench administrator, the Platform Owner or FinOps; the rest (time zone, notice days, evidence files, record
  keeping, the address in notices) on a new page, Workbench settings › Settings. Each value is checked, and each
  change is in the audit trail with the old and new value. Before, a database administrator changed them in SQL.
- **Load the directory now.** Admin › Directory quality asks the job server for a directory load; its new task looks
  every 15 minutes, loads the users from AD as the nightly run does, rebuilds the org chart, and the page says when
  it is done.

### Changed
- **The worker's Graph permissions.** Only `User.Read.All` and `LicenseAssignment.Read.All` are needed for the seats;
  `GroupMember.Read.All` and `AccessReview.Read.All` are optional (governance\deploy\Deploy-Production.md, step 5).
- **Seat groups page.** The group's name is its AD account name when members come from AD; the help says so.

### Known limits
- The AD reads were tested against a stand-in for AD, not a real directory: finding a group, ranged member reads,
  members in another domain of the forest, and access across a domain trust are untested here. Members in another
  forest (foreign security principals) and contacts are counted as not resolved, not matched.
- Members are matched through the Copilot database's `dash.Person` (SID and Entra object ID, which the license load
  records for license holders) and the Workbench's own people. A tracking group member who holds no license and is
  not yet in the Workbench's directory may match no Entra account: the run counts them.
- The on-request directory load and its scheduled task were checked by the tests and a parse of the scripts, not run
  on a job server.

## [3.5.0] - 2026-11-26

Control of AI spend, and of the agents. Leadership sees the model tokens each business unit (its L2 and L3
executives) uses through the AI gateway; Forecasting puts every spending limit on AI beside its spend, says which
will be reached before their period ends, and suggests next quarter's; Governance checks rules over the agents each
night and proposes what to do (tell the owner, quarantine, a new owner), for an administrator to decide. Licensing
sizes an Agent 365 purchase from who owns, delegates to and uses the agents, and a disabled account's license now
counts as reclaimable only after a grace period from its last use (90 days by default).

**Install over 3.4.0** (the change bundle runs from v3.4.0):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds seven tables (`audit.GatewayTokenDay`,
   `audit.SpendLimitSource`, `dash.TokenRoute`, `dash.SpendLimit`, `dash.SpendLimitSnapshot`, `dash.AgentPolicyRule`,
   `dash.AgentAction`), one procedure (`dash.usp_SyncSpendLimits`), their grants and nine settings; nothing is
   removed.
3. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md). No package is added; `Program.cs` registers three
   more services.
4. Check Admin › Access › *Disabled accounts: reclaim after* (90 days): from this release the reclaim counts, lists
   and files leave out disabled accounts used within it.
5. Optional, each when you are ready (docs\GATEWAY-LIMITS-AGENTS.md): the AI gateway (`GatewayServices`,
   `GatewayWorkspaceId`), the spending limits (`SpendLimitSources`), and agent actions (an app of their own, then
   `AgentActionsEnabled` 1). Until then each is a skipped step with a note, and the pages say what they need.

### Added

- **Agent 365 sizing** (Licensing, `/licensing/agent-365`): how many Agent 365 licenses the organization needs and
  what each way of buying costs. Agent 365 is licensed per user; Microsoft requires it for agents' owners and for people
  who let agents act with their access, and recommends it for everyone who uses a managed agent. The page counts each
  person once, in the narrowest of three tiers (owners; people who used an agent that signs them in with their own
  account; everyone else using agents), prices each option at `Agent365MonthlyPrice` (Admin › Targets and
  assumptions, 15 a user a month), shows the saving against licensing everyone, counts Microsoft 365 E7 holders apart,
  and lists the owners by name for the Licensing role.
- **A grace period before a disabled account's license is reclaimable** (`DisabledGraceDays`, Admin › Access,
  default 90 days, 0 to 365): a Copilot license on a disabled account counts as reclaimable only once that many days
  have passed since its last Copilot use, so someone on leave or disabled by mistake keeps it meanwhile. A license
  never used, or on an account gone from the directory, is reclaimable at once. Licenses on disabled accounts shows
  both (In the grace period, and a Reclaimable from column); its headline, its removal files and every other count of
  licenses to take back (Licensing, Unused licenses, the Forecast, Suite fit, Costs and savings, the daily brief, the start page,
  the leavers alert, the data API) count only those past it.
- **Model tokens by business unit** (Leadership, `/leadership/model-tokens`): the model tokens each business unit
  used through the organization's AI gateway, counts only. A business unit is an L2 and L3 executive pair
  (`TokenUnitLevels`, 2,3). A value the gateway stamps that is a person's sign-in is put in their unit by the org chart;
  any other value (a cost-center code) is routed once on the page, dated (`dash.TokenRoute`). Prompt and completion
  tokens, calls and models by unit; by L2 unit by month; by model; Foundry's tokens that did not go through the
  gateway; the values in no business unit, each with a Route form.
- **`tools/Import-GatewayTokenUsage.ps1`** (optional nightly step): the gateway's token metric (API Management's
  `llm-emit-token-metric` or `azure-openai-emit-token-metric`, from Application Insights) by day, gateway, business
  unit, model, agent and API into `audit.GatewayTokenDay`, and the gateway's `llm-token-limit` and
  `azure-openai-token-limit` policies into `audit.SpendLimitSource`. Settings `GatewayServices`, `GatewayWorkspaceId`
  (or `GatewayAppInsights`), `Gateway*Dimension`; delete guard `GatewayLimitMaxDropPercent`.
- **Spend limits** (Forecasting, `/forecasting/spend-limits`): every spending limit set on AI beside its spend, read
  only: Copilot spending policies (per person, environment, agent), the gateway's token quotas and rates, GitHub
  budgets, and limits an administrator enters. Each one's spend in its own period, its share, the projection at the
  last seven days' pace, the day it is reached, and next quarter's suggested value (the forecast at P80 or P95 plus
  headroom); one limit's burn-up and twelve months; each limit's business unit and warning share. The new alert
  *A spend limit will be reached* goes once a day to `SpendLimitAlertTo`, and, once `SpendLimitAlertToExecutives` is
  1, to each limit's L2 and L3 executives. Each period's end is kept in `dash.SpendLimitSnapshot`.
- **`tools/Import-SpendLimits.ps1`** (optional nightly step, `SpendLimitSources = @('Graph', 'GitHub')`): Microsoft
  365 Copilot spending policies from Microsoft Graph beta (`CopilotCostManagement-Policy.Read.All`,
  `CopilotCostManagement-Assignment.Read.All`) and GitHub enterprise budgets, into `audit.SpendLimitSource`; a change
  in the beta's shape is a note, not a failure. Delete guard `SpendLimitMaxDropPercent`.
- **Agent policies** (Governance, `/governance/agent-policies`): four rules checked each night over the Copilot Studio
  agents (no owner with an enabled account, unused, costly for few people, shared and not certified), each match a
  proposal (notify the owner, quarantine, give an orphaned agent to its former owner's manager) an administrator
  approves or rejects; a rule may approve its own Notify or Quarantine, never a new owner. Notify is emailed by the
  dashboard. Nothing deletes an agent.
- **`tools/Invoke-AgentActions.ps1`** (optional nightly step, off by default): carries out the approved quarantines,
  releases and new owners through the Power Platform API, with an app registration of its own
  (`AgentActions*` settings, `CopilotStudio.AdminActions.Invoke`), only when `AgentActionsEnabled` is 1, at most 50 a
  night; a second step checks the last week's quarantines and releases still hold. `-CheckOnly` and `-WhatIf`.
- Setup for the three: `docs/GATEWAY-LIMITS-AGENTS.md`.

### Known limits

- No AI gateway, Copilot spending policy, GitHub enterprise billing or Power Platform admin API in the lab: the three
  loaders are tested against local stand-ins shaped from Microsoft's and GitHub's documentation, and the pages
  against the demo data. To confirm in the first tenant: the dimension names API Management writes into Application
  Insights; the Graph beta's permissions being grantable to an app; the GitHub budgets response.
- Agent actions: Microsoft documents the quarantine and reassign calls for an administrator's own sign-in. Whether
  they accept the app's certificate sign-in (and whether the app must be registered as a Power Platform management
  app) is to be proven in a lab tenant before `AgentActionsEnabled` is turned on; `-CheckOnly` reports it. The
  concept pages give `api-version=1`, the API reference `2024-10-01` (used; `-ApiVersion` changes it). That the agent
  workbook's AgentId is the API's bot id, and its environment name the API's display name, is assumed.
- Spend limits: a gateway quota's counter key is taken to be the business unit the gateway stamps; a limit a minute
  or an hour is listed but not measured (the gateway's counts are by day); an agent's or a GitHub cost center's limit
  is not measured (their spend is not loaded at that level); a group's per-person policy is measured over everyone.
- Agent 365 sizing: who must be licensed for delegation is Microsoft's to confirm; the page names it an assumption.

## [3.4.0] - 2026-11-26

Every day, for the people who run AI. Executives get a daily brief (the week against the one before, what AI costs and
returns, this month's AI bill against its budgets, what changed since yesterday and what to act on, by email too) and
the whole AI bill in Azure: every AI service, actual and amortized, at a subscription, billing account or EA scope,
against the budgets and the month's forecast, with an alert when a budget is forecast to go over. Agent builders get My
agents: who uses their agents, whether they come back, what they cost and which are falling. Each section has a color
of its own.

**Install over 3.3.0** (over 3.2.0 or 3.2.1, their steps as well; the change bundle runs from v3.2.0):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds three tables (`audit.AiCostDay`, `audit.AiBudget`,
   `audit.AiCostForecastDay`) and their grants; nothing is removed.
3. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md). No package is added, and `Program.cs` and the project
   file are unchanged.
4. To read the whole AI bill where it is billed, give the Foundry load's app Cost Management Reader there (Billing
   account reader for a billing account) and add `AiCostScopes` to `copilot-audit.settings.psd1`
   (docs\FOUNDRY-USAGE.md); without it, the bill is read in each subscription of `FoundrySubscriptions`. Try it first:
   `.\tools\Import-FoundryUsage.ps1 -CheckOnly`.
5. Grant the Leadership section to the executives who should start their day with the brief, and tell agent builders
   about My agents (the Agents section).

### Added

- **The whole AI bill in Azure.** The Foundry load reads what every AI service costs as Cost Management bills it, not
  only the Foundry accounts: Copilot Studio and the Power Platform billed to Azure, Microsoft 365 Copilot
  pay-as-you-go, AI Search, Machine Learning and Bot Service (`audit.AiCostDay`). Four ways wider than before:
  - **Copilot Studio and Power Platform meters**: each line under its service, Copilot Studio apart from the rest of
    the Power Platform by its meter.
  - **Amortized cost** beside actual cost: a reservation (PTU, say) billed on its day, or spread over the days it covers.
  - **Billing-account and EA scopes**: `AiCostScopes` names where to read it (a subscription, a billing account, an
    enrollment or a department); by default each subscription of `FoundrySubscriptions`. `AiCostResourceTypes`
    replaces the resource types read.
  - **Budgets and the forecast**: each scope's budgets, spent and forecast (`audit.AiBudget`), and Cost Management's
    forecast of the month's days still ahead (`audit.AiCostForecastDay`).
  Each read is optional: one Azure refuses is named in the run's detail, and `-CheckOnly` tries each.
- **Daily brief** (`/leadership/brief`), the executive's first page of the day: people using Copilot and interactions
  in the last 7 days against the 7 before, adoption, new agents, AI spend a month and its return, this month's AI bill
  against the monthly budgets, saved to date, licenses on disabled accounts, and what to act on this week (the three
  biggest savings, then What to act on's largest lists), each figure opening the page behind it; and *Since yesterday*:
  the newest day against the same weekday a week before, the agents first used that day, the security signals that
  day (Security role), and the AI bill's newest day against the 7 before. It can be subscribed to daily: its email
  carries the figures and both lists of sentences (they name no one; tables and lists of people are still never sent).
- **AI spend across Azure** (`/leadership/ai-spend`): the whole AI bill by service, actual and amortized, the
  reservations' effect, this month billed and forecast, each budget used and forecast, spend over time by service, what
  grew fastest (the last 7 days against the 7 before), and the 25 costliest AI resources. Each service opens a view of
  its own (`?service=`): its spend over time, its meters, what grew and its resources. A budget forecast to go over
  heads the daily brief's list to act on.
- **My agents** (`/agents/mine`), an agent builder's own page: the agents they own, used in the period, the people using
  each across the organization, how many came back, interactions, Copilot Credits a month (estimate), whether it is
  growing or falling (its people in the last week against the week before) and the trend, and
  the agents of theirs in the agent list nobody used. Whole-organization viewers and administrators may open any
  owner's.
- **Agent detail** adds what its builder checks every day: interactions in the last 7 days against the 7 before, its
  Copilot Credits a month (estimate), and its owner, opening their My agents.
- **The weekly report email** has an *AI bill* line under *Money found*: this month's AI services in Azure, billed so
  far and forecast, within or over the monthly budgets.
- **Board pack** has the AI bill in Azure a month by service, the last six months and this one so far.
- **Agents in use** has each agent's Copilot Credits a month (estimate), and each owner opens their My agents (for
  whole-organization viewers and administrators).
- **An alert when an AI budget is forecast to go over**: to the licensing addresses, once a week while it lasts, with each
  budget's forecast and spend so far; its tick under Admin › Alerts and digests › *When to alert* turns it off.
- **Start your day** on the start page: the daily brief, My agents and AI spend across Azure, for those who may open them.
- **Data sources** lists the whole AI bill as a source of its own.

### Changed

- **Color by section.** Each menu section has a hue of its own, in the light and dark themes: the page's eyebrow, its
  headline figures' top edge, panel titles, the section's dot in the menu and its card on the start page. A figure's
  tone (good, a warning, critical) colors its edge and value; statuses in tables are colored tags with their word.

### Fixed

- From a review of the release before it went out: AI spend set a month against quarterly and yearly budgets too (only
  the monthly ones now); the brief's newest AI bill day and *Growing fastest* used a day Azure was still filling in (the
  day before it now); a budget filter over 4,000 characters lost that scope's budgets (it is cut); My agents' total of
  people could reveal an agent under the minimum group size by subtraction (it adds up the agents shown); the budget
  alert called every budget at a scope an AI budget (*Azure budget*, saying it counts what its own filter says).
- Four of the new headline figures opened a page with another number (found by the figure-link check before
  release): the brief's week figures now open their pages over the same 7 days, its return Costs and savings, and AI
  spend's Copilot Studio figure its own service view. A figure may now open its page over another period.
- The email of a report that counts the whole organization (My agents, AI spend across Azure, the AI platforms
  pages) named the subscriber's part of it under its title; it says *Whole organization*.
- My agents counted an owner's agents' people across the organization but their credits within the viewer's part
  of it; both are now the organization's.
- **Agent detail failed now and then** (since 3.1.4) with an error page: its four reads, run side by side, shared one
  set of parameters, which the database library writes into as it runs. Every statement now runs with parameters of
  its own, so no page can meet it again.
- **With one cost scope, the Foundry load stopped at its last line** (found by the SQL suite before release): one scope
  is now still a list.
- The layout audit (`tools/dev/ui/ui_audit.py`) counted a page that failed as fine: it now marks the error page, and a
  part replaced by an incident reference, as FAILED. `AUDIT_THEME=dark` checks the pages in the dark theme.
- A page asking whether a table holds rows failed where the table was not there yet (the statement named it): Foundry
  overview and the AI pages before their load's tables existed. It now asks in two steps.
- The SQL integration suite's time-zone check says what the installer answered when it fails (it failed once on a
  tag's run and passed when run again).

### Known limits

- **Not run against real Azure.** The wider AI bill (both cost types, budgets, the forecast, billing-account and EA
  scopes) and `-CheckOnly`'s new lines were tested against a stand-in that answers as Microsoft documents; none has run
  on a real subscription or billing account. The first real run (`-CheckOnly`, then a load) is the test.
- **Scopes must not overlap.** A billing account and a subscription billed to it, both in `AiCostScopes`, count that
  subscription's AI cost twice on every page.
- **Budgets are the scope's, not AI's alone.** A budget counts what its own filter says (a whole subscription, say);
  the pages and the alert show the budgets set at the scopes read, monthly ones against a month.
- **Reservation purchases.** Actual cost is read for the AI resource types; a reservation's purchase line may carry
  no AI resource and so not be in *Actual* (its use is in *Amortized*). Unverified against a real bill.
- **One currency.** Costs billed in two currencies are added up under the more common one.
- **Agent detail's credits** are estimated for the viewer's part of the organization, My agents' for the whole of it:
  a viewer who sees part of it reads two figures.
- **Speed with real cost data at scale** is untested: the lab database (160 million interactions) has no Azure bill,
  so AI spend and the Foundry pages showed their not-loaded note there. Their tables are small (a row per resource,
  meter and day).

## [3.3.0] - 2026-11-25

Foundry and GitHub Copilot join the ledger. A new AI platforms section gives the teams that run them six pages of
their own: what Foundry costs and what is idle, under-used or retiring, each account's posture, and GitHub Copilot's
seats, the people behind them and each organization's settings. The two loaders read more (account posture, content
filters, model retirement, reserved capacity, every AI account in reach; who each GitHub login is, and each
organization's settings) and can check their access before a first load. Each AI resource has a page of its own.

**Install over 3.2.1** (over 3.2.0, 3.2.1's steps as well):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds seven tables (`audit.GitHubIdentity`,
   `audit.GitHubCopilotPolicy`, `audit.FoundryAccount`, `audit.FoundryContentFilter`, `audit.FoundryModelCatalog`,
   `audit.FoundryAccountSeen`, `dash.GitHubIdentityMap`), three columns (`RaiPolicy` on `audit.FoundryDeployment`,
   `PtuUtilizationAvg` and `PtuUtilizationMax` on `audit.FoundryUsageDay`), two settings and the Platforms role;
   nothing is removed.
3. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md). No package is added, and `Program.cs` and the project
   file are unchanged.
4. Grant the AI platforms section to the Foundry and GitHub platform teams (Admin › Access), with *Named people* for
   those who should see who holds each GitHub seat.
5. Where the Foundry or GitHub load runs, try its access first: `.\tools\Import-FoundryUsage.ps1 -CheckOnly` and
   `.\tools\Import-GitHubCopilotUsage.ps1 -CheckOnly`. For an enterprise of managed users, add `scim:enterprise` to the
   GitHub token.

### Added

- **AI resource detail** (`/governance/ai-apps/resource`): each resource's name on AI apps beyond Copilot opens a page of
  its own, with the apps that call it (calls, identity share, failures, first and last day, and an estimated cost each:
  the resource's cost shared by calls), calls and failures over time, the departments calling with their own identity
  (counts only), and, where the Foundry loader runs, its deployments, models, tokens and Azure cost by meter. It can be
  subscribed to once a resource is chosen.
- **The AI platforms section and the Platforms role.** A menu section of its own for the Foundry and GitHub Copilot
  platform teams, granted like every section (Admin › Access, access profiles, `Invoke-CopilotMaintenance.ps1 -Sections
  platforms`). It lists AI apps beyond Copilot and AI resource detail now; the Foundry and GitHub pages join it. The
  Platforms role (with *Named people*) opens its lists that name people, the GitHub Copilot seat holders, as they come.
  `dash.RoleGrant` and `dash.AccessProfileRole` accept it (widened, nothing removed).

- **`-CheckOnly` on both loaders** (`tools\Import-FoundryUsage.ps1`, `tools\Import-GitHubCopilotUsage.ps1`): sign in, try
  each read once, write nothing, and say per part OK, MISSING (with the role or scope to give, and where) or NOTE
  (optional). Exit code 0 when everything the load needs can be read; no database is needed.
- **Foundry: what each account is and how it is run.** The load also keeps each account's network access, key sign-in,
  managed identity, logging (diagnostic settings) and tags, owner, cost center and app among them
  (`audit.FoundryAccount`); its content filters and whether any is looser than Microsoft's default
  (`audit.FoundryContentFilter`, and `RaiPolicy` on each deployment); when each deployed model retires
  (`audit.FoundryModelCatalog`); a provisioned deployment's daily use of its capacity (`PtuUtilizationAvg`,
  `PtuUtilizationMax` on `audit.FoundryUsageDay`); and every Azure OpenAI and Foundry account the app can see in any
  subscription (`audit.FoundryAccountSeen`, from Azure Resource Graph). Data sources' Foundry card says how many sit in
  subscriptions not loaded, whose usage and cost are not counted.
- **GitHub: who each login is, and each organization's Copilot settings.** For an enterprise of managed users, its
  SCIM identities (`audit.GitHubIdentity`: the UPN, and the login GitHub gives it, by GitHub's rule with the
  enterprise's short code, `GitHubShortcode` or read from the seats); each organization's Copilot settings
  (`audit.GitHubCopilotPolicy`); and `dash.GitHubIdentityMap`, an administrator's list of logins and people for
  enterprises of personal accounts. The token needs `scim:enterprise` for the identities.
- **The new parts never fail a load.** One Azure or GitHub refuses is named in the run's detail (*Not read
  (optional)*) and the run ends as it would have; an install with only the 2.6.2 roles or scopes still ends Succeeded.

- **The AI platforms pages.** Six pages in the AI platforms section, over what the two loaders keep:
  - *Foundry overview* (`/platforms/foundry`): spend in the period, spend on accounts that answered nothing, idle
    deployments, deployments retiring soon, reserved capacity under-used, AI accounts not loaded; spend over time and by
    account; tokens, cost and the price of a million tokens by model.
  - *Foundry deployments* (`/platforms/foundry/deployments`): every deployment with its use, last day used, reserved
    capacity used, retirement day, content filter and owner, filtered as the overview's figures open it.
  - *Foundry posture* (`/platforms/foundry/posture`): each account against five checks, with what to fix.
  - *GitHub Copilot overview* (`/platforms/github`): seats, active and idle (priced as Costs and savings prices them),
    code accepted, billed, daily active users, seats by organization, premium requests by model, and the people
    holding both Copilots.
  - *GitHub Copilot seats* (`/platforms/github/seats`, the Platforms role): every seat and its person, filtered to idle,
    never used, held by leavers, or no person matched; paged, searched, sorted and exported in SQL.
  - *GitHub Copilot posture* (`/platforms/github/posture`): each organization's settings beside GitHub's
    recommendation, and the ones that differ.
  Idle is `CostIdleDays`, as on Costs and savings; two new settings, `ModelRetirementWarnDays` (90) and
  `PtuLowUtilizationPercent` (50). Data sources' GitHub and Foundry cards open them. The demo has data for each.

### Fixed

- **License inventory's *Licensed today* opened a page with another number.** It linked to Licenses on disabled
  accounts, which counts something else. It now links nowhere, and a figure of its own, *On disabled accounts*, counts
  the add-on licenses on disabled or departed accounts as that page does and opens it; its note says how many more hold
  Copilot only inside a suite (Suite fit's).
- **Admin › Access's section boxes lowercased product names** in their information (*copilot studio makers*,
  *microsoft 365 workload owners*): each now reads *Agents (Copilot Studio makers and the center of excellence): ...*.
- **The figure-link audit's list of deliberately related links** named Better with a license's figure by an old label,
  so *Cost of their credits* was reported as not found; it is listed by its current name.

### Known limits

- **Not run against real Azure or GitHub.** Every new read of both loaders, and `-CheckOnly`, was tested against
  stand-ins that answer as Microsoft and GitHub document; none has run on a real subscription or enterprise. The
  first real run (`-CheckOnly`, then a load) is the test; what it finds goes into 3.3.1.
- **A managed user's login is worked out, not read.** GitHub's SCIM list gives each person's UPN, not their login; the
  login follows GitHub's rule for Enterprise Managed Users (the UPN before the @, other characters made hyphens, then
  `_` and the short code). It matches the one real login checked, not yet a whole enterprise. Whether SCIM can be read
  where the enterprise signs in with OIDC is unverified.
- **GitHub's feature and model policies are not read** (their endpoints are in preview): the posture page shows each
  organization's Copilot settings from its billing endpoint only.
- **The administrator's list of GitHub logins and people** (`dash.GitHubIdentityMap`) has its table, but no page to
  edit it yet: rows go in by SQL.
- **Reserved (PTU) capacity use** was tested with stand-in metrics only: no provisioned deployment was available.
- **The joining guide** (`docs/FOUNDRY-AND-GITHUB.md`) is not written yet; FOUNDRY-USAGE.md and GITHUB-COPILOT-USAGE.md
  cover the setup and `-CheckOnly`.
- **Cost per app on a shared AI resource** is an estimate on AI resource detail: the resource's cost shared by calls.

## [3.2.1] - 2026-11-25

The AI ledger: the dashboard now says what it is and answers three questions on its start page, what is spent on AI,
whether it is worth it, and whether it is under control. It keeps the money saved and found month by month, shows what
each report is built from on a new Data sources page, and names the apps behind each Azure AI resource. Report
subscriptions now wait for a report's choice before they can be made.

**Install over 3.2.0:**

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds one table (`dash.SavingLedger`), one procedure
   (`dash.usp_RefreshSavingLedger`) and one setting (`WeeklyReportSavings`); nothing is removed. The next nightly
   refresh fills the ledger's past months from the first license export.
3. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md). No package is added, and `Program.cs` and the project
   file are unchanged.
4. Optional: change or blank the header's line with `Insights:Tagline` in `appsettings.Production.json`.

### Added

- **Data sources** (`/sources`, in the menu under *Start*): what the reports are built from, for everyone the dashboard
  lets in. A card for each of nine sources says whether it is connected, late, failed or not connected, when it last loaded,
  the newest day it holds and the reports it opens (only those the viewer can open). A source not connected says what it
  would add and what it needs. The top line counts the sources connected and says which AI spend the costs cover. It names
  no one and reads only each load's own run table, so it needs no new table and no grant.
- **Money found to date.** A saving ledger (`dash.SavingLedger`, new, additive) keeps the money saved and found a month
  at a time. *Saved* is the Copilot licenses taken back after this dashboard's exports named them, written each night by
  `dash.usp_RefreshSavingLedger` (called by `dash.usp_RefreshDashboard`): the month in progress is rewritten, a month gone
  by keeps its amount, so a change of price never rewrites the past. *Found* is the savings Costs and savings finds, by
  confidence, written each time the page works them out for the whole organization. Shown as *saved to date* under
  Costs and savings' *Already saved* tile, as one line on the start page for the people that page is for (each figure
  opens it), and as the weekly report's first line (`WeeklyReportSavings`, 1; 0 leaves it out). Suite moves are never
  counted.
- **The three questions.** The start page opens with three cards, *What are we spending on AI?*, *Is it worth it?* and *Are
  we in control?*, each with one figure that opens the page showing the same number (Costs and savings' spend and return,
  the licenses on disabled accounts) and the pages that answer it, shown only to those who may open them. The header
  says what the product is under its name: *The ledger of AI use, cost and control, kept in your own SQL Server*
  (`Insights:Tagline`; empty leaves it out).

### Changed

- **AI apps beyond Copilot names each resource's apps.** The *Apps named* column of *Each resource* lists the apps the
  calls name (`ApplicationName`), most calls first, each with its calls on hover, and says how many calls name no app;
  it was a count. The CSV has the names too.
- **A report subscribed to only once its choice is made.** A report that shows nothing until something is chosen on it,
  *Compare two teams* (its two managers), *Agent detail* (an agent) and *App detail* (an app), offers *Email me this
  report* only once the choice is made, and the subscription keeps it. Until then the report's top says what to choose.
  A subscription without its choice is refused, and one made in 3.2.0 pauses at its next send, saying what to choose.
  *Person record* would need a person chosen too, but it names a person, so it is still not sent.

### Known limits

- **Tested on the lab's demo data, not the client's.** The start page's figures, the ledger's first fill and the Data
  sources cards were checked against the pages they open on a copy of the demo database; the ledger's back-fill of past
  months has not run against a long history of license exports.
- **Saved counts a whole month** from the month a license is seen gone, at the price that month; a license given back
  stops counting from the month it is held again.
- **Found is written when Costs and savings is worked out for the whole organization** (each morning's pre-cache does
  it); a site without the pre-cache writes it on the first visit after the data changes.
- **The figure-link audit does not read the start page's cards or the money line**: each figure was checked by hand
  against its page (spend, return, licenses on disabled accounts, saved to date, found with high confidence).
- **Four figure links on pages this release does not touch** do not find their number on the demo data: Licensing ›
  License inventory's *Licensed today* (3 periods) against Licenses on disabled accounts, and Better with a license's
  *Cost of their credits* against Credit use. Neither page nor its data changed since 3.2.0; they are left for a later
  release.
- **Data sources leaves out the AI gateway** (not built yet) and the Workbench's own sources, which keep their page in
  the Workbench (Sync and freshness).

## [3.2.0] - 2026-11-24

Report subscriptions: anyone can have a report sent to them by email, on a schedule they set themselves. The email
holds the report's headline figures and its charts as images, never its lists, and is built at each send with the
person's access as it is then. And the Preview role now opens every beta report.

**Install over 3.1.7** (from 3.1.6, the same steps; 3.1.7's own steps are included):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds two tables and four settings; nothing is removed.
3. Build and deploy the dashboard (docs\BUILD-FROM-SOURCE.md). No package is added: the chart images are drawn with
   Windows' own graphics library.
4. On Admin › Email, set the dashboard's address, so the emails link to their report.

### Added

- **Email me this report.** A link at the top of every report that is not a list of named people (54 of the 77)
  opens *My subscriptions* (menu, under *Start*) with the report, its period and its filters ready. The person chooses
  the period, how often and when: **daily, on weekdays, for a period of up to 30 days; weekly or monthly for any
  period**, at a time on the hour or half hour from 07:30 to 22:00 in the dashboard's time zone. On the same page they
  change, pause, stop, or **Send me one now** to see how it looks.
- **The email.** The report's headline figures, then each panel's charts as PNG images with their legend, event key and
  notes, and an *Open the report* button with the same period and filters. Tables and lists are never sent. It goes
  only to the person's own address from the directory, through the email set on Admin › Email, logged there as
  *Subscription*.
- **Access checked at every send.** The report is built as the person would see it at that moment: their grants by
  name and by account, their AD groups as the nightly directory load records them, their Entra groups through Microsoft
  Graph, their sections, beta and turned-off reports, privacy mode. If they can no longer open it, nothing is sent and
  the subscription pauses, saying why, on their page. Subscribing is refused, with the reason, when their access comes
  only through an AD group the directory load does not record.
- **Late data.** An email due before the night's refresh has ended waits for it until `SubscriptionWaitUntil` (12:00),
  then goes with a line saying how old its figures are. One more than 12 hours late (the site was down) is not sent.
- **Several web servers.** Each send is claimed once (`dash.ReportSubscriptionSend`), so it goes from one server only.
- **For administrators.** Admin › Alerts and digests › *Report subscriptions*: on or off, the most per person (20), the
  earliest time (07:30) and how long to wait for the refresh. A full administrator sees everyone's subscriptions on
  *My subscriptions*, with the last week's sends, and can pause or stop any. The digests administrators set up for a
  list of recipients are unchanged.

### Changed

- **Preview opens every beta report.** Preview is ticked in Admin › Access › *Grant access* › *Other roles*, like the
  other roles, and opens every report marked Beta, inside the sections the person already sees. The step that ticked
  beta reports one by one is gone. A Preview grant made in 3.1.6 still opens the reports it names; ticking Preview for
  that person again opens every one. Access profiles can include Preview. `Invoke-CopilotMaintenance.ps1 -Task
  GrantRole -Role Preview` grants it.

### Known limits

- **Not tested at the client.** Tested on this project's demo database: subscribing from a report, a daily send at its
  time, Send me one now, the late-data note, and a subscription that paused when its section grant was removed, each to
  a local mail server; the email was checked as HTML. Not tested with Exchange Online, the client's relay, Outlook's
  own rendering of the images, or real AD and Entra group grants.
- **The charts need Windows.** They are drawn with GDI+, in every Windows Server; on a server without it (another
  operating system, or Server Core without it) the email has its figures and link, and says a chart could not be drawn.
- **A failed send is not tried again.** Its reason is on the person's page and in Admin › Email's log; the next one goes
  at its time.
- **Times are the dashboard's time zone** (Admin › Access), not each person's.
- **An AD group only Windows knows.** Access that comes only through an AD group the nightly directory load does not
  record cannot be checked without the person signed in: subscribing is refused, and an existing subscription pauses.
## [3.1.7] - 2026-11-24

Copilot licenses assigned and removed through a group are counted. Where Copilot is assigned through a group
(group-based licensing), the audit log records no Copilot license change, so License inventory showed 0 assigned and
0 removed, and License changes listed none, however many licenses changed. They are now counted from the nightly
license lookup as well.

**Install over 3.1.6** (from 3.1.4 or 3.1.5, do their steps as well):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds two tables and updates `bi.usp_RefreshBi`; nothing is
   removed. Its bi refresh counts the assignments at once.
3. The dashboard has no change in this release: a server on 3.1.6 keeps its dashboard.

A server that ran `Fix-CopilotLicenseChanges-3.1.6.sql` (attached to 3.1.6) has this already; installing 3.1.7 over it
is fine.

### Fixed

- **Assigned and removed were 0 when Copilot is assigned through a group.** The license-event load reads the audit
  log's license changes, and a license a group assigns or takes away leaves none there. `bi.FactLicenseChange` now
  also counts, where no audit record has the change:
  - **an assignment** on each holder's licensed-since date from the nightly license lookup (`LicensedSinceUtc`),
    back as far as those dates go, where the person has no Copilot license change in the audit log from the day
    before it on;
  - **a removal** for each license the lookup no longer finds, compared with the holders at the refresh before
    (`audit.CopilotLicenseHolder`, `audit.CopilotLicenseRemoval`); the license's licensed-since date stays counted as
    its assignment.

  They are marked `RecordId` `lookup:…` and `ChangedBy` `(license lookup)`, which License changes shows as who made
  them.

### Known limits

- **Removals count from the first refresh after the install.** Nothing recorded the licenses a group took away before,
  so the periods before it show none.
- **A removal is dated by the lookup that saw it,** not the minute it happened: it went between that night's lookup and
  the one before.
- **A lookup that fails is not a mass removal**: when it finds under 85% of the holders of the refresh before (100 or
  more), no removal is recorded that night and a warning is in the refresh's messages. A real cut of more than 15% in
  one night is recorded the next night after it, once the holders are taken from a lookup that worked.
- **Licensed since is when the current assignment began.** A license re-processed by Entra (a group change, a license
  moved between groups) can start a new licensed-since date, counted as an assignment that day.
- **The licensed-days trend is unchanged**: it already came from the lookup. A license removed before 3.1.7 still
  leaves the history thinking it was never held.
- **Tested** with the SQL integration test (an assignment from licensed-since, a removal recorded once, the assignment
  kept, nothing counted twice), and on a fresh 3.1.6 install with the 3.1.6 fix script run as SSMS runs it; not on the
  client's data.
## [3.1.6] - 2026-11-24

Beta reports and success stories. An administrator can put a report in beta, so only administrators and the people
given a preview of it see it, without a new section. And people can share what Copilot did for them, in their own
words: curators approve the stories and tick the ones the weekly Copilot report quotes, under "In their words".

**Install over 3.1.5:**

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds two tables (`dash.SuccessStory`, `dash.SuccessStorySend`)
   and two settings, and lets the role grants take Preview and Stories. Nothing is removed or narrowed.
3. Deploy the dashboard package (`copilot-insights-v3.1.6.zip`) on each web server (with `-SiteName` and
   `-ApplicationPath` where it is an application inside a site).
4. Grant the curators the **Stories** role (Admin › Access › Grant access › Other roles), and, if they want a reminder
   the day before the report, set *Remind the curators at* (Admin › Alerts and digests › Weekly Copilot report).

### Added

- **Beta reports.** Admin › Reports shown has a **Beta** box beside each report. A beta report is shown only to full
  administrators and to the people given a preview of it, with a *Beta* badge in the menu and on the page; for anyone
  else it is gone, as a report turned off is (not in the menu, the start page or search, refused at its address).
  Untick Beta to show it to everyone with its section. Kept as `Beta:<path>` rows in `dash.Setting`.
- **The Preview grant.** Admin › Access › Grant access has a step *Beta reports they preview*: tick the beta reports a
  person or an AD or Entra group may open. A preview opens a report only inside the sections the person sees already,
  as those sections show it (their own team or the whole organization, named lists, minimum group size, privacy
  mode). It is a role of its own (Preview), not an Admin role: it opens no section, no Admin page and no usage data,
  and lets no one past the dashboard's level limit. Granting it again replaces the reports ticked.
- **Success stories** (menu: *Success stories*, open to everyone the dashboard lets in). Anyone shares a story: the
  quote, the app or agent, the kind of work, minutes saved a week, and whether the report may name them. They change
  or withdraw it until a curator approves it, and see what became of it (with the reason, if declined).
- **The Stories role** curates them: approve or decline (with a reason), change the words (each change in the audit
  log with the text before it; the status stays), tick approved stories for the next report, delete. A story only
  moves forward (entered, approved, sent; declined and withdrawn end it); nothing sends it back. A sent story can be
  ticked again on purpose, after a question. A full administrator restores a deleted story or deletes it permanently,
  which also removes its earlier text from the audit log. The words of a story are not copied into the audit record of
  the form that sent them.
- **"In their words" in the weekly Copilot report.** `Send-CopilotWeeklyReport.ps1` quotes the ticked stories (up to
  *Success stories quoted*, 3 by default, oldest approved first) in the email and text version, and lists every
  approved story in the workbook's new *Stories* sheet. A report sent marks its stories sent with the week and clears
  their ticks; a preview or a send with `-To` marks nothing. A story names its person only where they agreed and
  privacy mode is off; otherwise "a colleague in" their department, or "a colleague" where the department is smaller
  than the minimum group size.
- **The curators' reminder.** The day before the send day, from the send time, one email a week to *Remind the
  curators at* when stories wait for review or none is ticked. Empty (the default): no reminder.

### Known limits

- **Tested** with the dashboard's unit tests (the access rules, the story's steps, the naming), the SQL integration
  test (the role checks, the story tables, purge), every script suite and the analyzer, and on a local demo dashboard.
  The weekly report's stories were checked with `-Preview` against a local database; **no report was sent through a
  real mail server**, and the reminder was not received by anyone.
- **A preview needs its section.** Someone given a preview of a report in a section they do not see gets the section's
  refusal, as for any report there.
- **The morning pre-cache leaves beta reports out**, so their first visit each day builds them (as fast as before).
- **Purging a story** removes its words from the table and from the audit log's edit lines. A weekly report already
  sent, and its saved copy on the job server (`reports\<week>`, when `KeepCopies` is on), keep them.
- **A dashboard from before 3.1.6** on the same database (a farm part-way through an upgrade) ignores the Beta setting
  and shows a beta report to everyone with its section. Upgrade every web server.
- **Preview and Stories are granted on the dashboard.** `Invoke-CopilotMaintenance.ps1 -Task GrantRole` takes
  `-Role Stories`; a Preview grant, which names its reports, is made in Admin › Access only, and an access profile
  cannot carry one.
## [3.1.5] - 2026-11-24

Page speed, second round: every page in the Leadership and Agents sections opens in under 3 seconds on a first visit
at any period and scope (most in under 2), and so do the slowest pages elsewhere, among them the compliance pages,
Usage by license, Security signals, Models and controls, Conversation depth, Suite fit and Credit use. Nothing a page
shows changes: every figure is the same number, worked out the same way.

**Install over 3.1.4** (from 3.1.2 or 3.1.3, do their steps as well):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`). No setting is new.
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (with `-TrustServerCertificate` where the
   server's certificate does not match its name). It adds the new tables and a procedure (nothing is removed), and its
   dashboard refresh builds the new resource totals whole the first time: about 4 minutes in the lab at 160 million
   interactions.
3. Deploy the dashboard package (`copilot-insights-v3.1.5.zip`) on each web server. Where the dashboard is an
   application inside a site (a virtual directory such as `/CopilotDashboard`), give the installer `-SiteName` and
   `-ApplicationPath`: without them it makes a new site of its own.

Until the first refresh after the install, the pages read as 3.1.4 did: the same figures, at 3.1.4's speed.

### Changed

- **Faster first visits, second round.** Measured in the lab at 160 million interactions over two years with the query
  cache off (every visit a first visit), each page's slowest period and scope, against 3.1.4:
  Oversharing hotspots 12.6 s to 2.2 s; Usage by license 7.9 s to 3.4 s; Labeled content by unit 6.8 s to 1.0 s;
  Sensitive content 6.5 s to 2.2 s; Access to labeled content 4.8 s to 2.3 s; Security signals 4.3 s to 1.2 s; Credit
  use 3.6 s to 2.8 s; Conversation depth 3.3 s to 2.7 s; Models and controls 3.1 s to 3.2 s; Suite fit 3.1 s to 1.2 s;
  What to act on 8.2 s to 5.1 s; Costs and savings 5.1 s to 4.0 s; Board pack 3.5 s to 2.8 s; Agents costing credits
  2.3 s to 1.0 s. Every other Leadership and Agents page was under 2.3 s at its slowest. Every page and its times:
  `plans/3.1.4-page-speed/results-315.md`.
- **New totals for the resources Copilot read.** The nightly dashboard refresh now also keeps, per person, the
  resources read by type, label, file type and blocked; labels and sites from the daily rollup; each person's last
  days at each site; and conversations by app and length (`dash.usp_RefreshResourceTotals`, tables `dash.ReadMix`,
  `dash.ReadMixPeriod`, `dash.ResourceItem`, `dash.ResourcePeriod`, `dash.SiteReader`, `dash.SessionSpan`,
  `dash.SessionPeriod`; see docs/SCHEMA.md). The compliance pages and Usage by license read them.
- **Less work on the pages without new totals.** Trends that need no license counts no longer read the license days;
  units are counted from their trend points; the board pack's period before is summed from whole weeks; the cost
  model counts its license months from each day's holders; Suite fit works out each kind of holder's fit once; the
  protected levels are written into the statement; the leavers' last use is settled once; Conversation depth reads the
  sessions once.
- **The nightly refresh** builds the resource totals too: in the lab, a nightly dashboard refresh took 934 s (about 15.5 minutes), of which
  152 s were the new totals; it was 825 s in 3.1.4. The first one after the upgrade builds them whole, about 4
  minutes more. They take about 1 GB more in the Copilot database at 160 million interactions.

### Known limits

- **The bar for this release was 6 s** at a page's slowest period and scope on a first visit, set by the user, with
  Leadership and Agents the priority. Over 3 s at their slowest: What to act on (5.1 s, the whole organization: it
  builds the whole cost model for its savings line), Costs and savings (4.0 s), Apps and agents (3.5 s), Usage by
  license (3.4 s) and Models and controls (3.2 s). In earlier runs the same day, on a quieter server, Apps and agents
  took 1.2 s, What to act on 2.9 s and Costs and savings 1.8 s: these times swing with what else the server is doing.
- **Measured with the query cache off.** Every visit was a first visit. With the cache on (the default), a page already
  built since the last data change opens from memory, and the 07:00 pre-cache builds the whole organization's pages.
- **Only the pages this release worked on were measured again**: the Leadership and Agents sections and the ten slowest
  pages elsewhere. The other pages read some of the same shared code; they were under 2 s in 3.1.4 and were not timed
  again.
- **Synthetic lab data on one server**: 160 million interactions over two years, 210,000 people, 8 processors, SQL
  Server 2025 Enterprise Developer at MAXDOP 6; not the client's data or hardware.
- **Same figures, checked**: every changed page's text at 30 days, 730 days and All data, for the whole organization and
  a team, matched 3.1.3's, apart from the date a page was printed and the time of the last refresh. The SQL integration
  test checks every new total against the rows under it.

## [3.1.4] - 2026-11-24

Page speed only. The nightly refresh now keeps each person's totals for every period a page offers, per week, per app,
agent, use case, license type and model, and the Copilot Credit counts, so a page's first visit sums a few hundred
thousand rows instead of scanning 160 million interactions. Nothing a page shows changes: every figure is the same
number, worked out the same way.

**Install over 3.1.3** (from 3.1.2, do 3.1.3's steps as well):

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`). No setting is new.
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once. It adds the new tables and columns (nothing is
   removed) and runs the dashboard refresh, which builds the new totals whole the first time: about 35 minutes in the
   lab at 160 million interactions on 8 processors, less with fewer interactions. Run it outside the nightly window.
3. Deploy the dashboard package (`copilot-insights-v3.1.4.zip`). The Workbench worker does not change.

Until the first refresh after the install, the pages read the days as 3.1.3 did: the same figures, at 3.1.3's speed.

### Changed

- **First visits are faster.** Every page reads totals the nightly refresh keeps: each person's sums over each period
  (7 days to All data, ending on the last two days the data can end on), per week, per app, agent, use case, license
  type and model, the interactions with each of three flags, the Copilot Credit counts per person and agent, each
  person's last day at each site with labeled or blocked content, who held a license at each week's end, and each
  day's license holders. Independent queries on a page run side by side. Measured in the lab at 160 million interactions
  over two years with the query cache off (every visit a first visit), against 3.1.3 on the same data:
  the median first visit fell from 0.99 s to 0.39 s, the 90th percentile from 9.6 s to 1.9 s, and the slowest from
  42 s to 12.6 s; 59 of the 78 report pages stay under 2 s at their slowest period and scope (28 in 3.1.3), and 43 under
  1 s (22). Agents in use went from 42 s to 1.7 s, Apps from 37.5 s to 0.8 s, Forecast from 27 s to 1.0 s, Overview from
  24 s to 2.5 s. Every page and its times: `plans/3.1.4-page-speed/results-160m.md`.
- **The org chart on every page is cheaper.** The parts of the organization to drill into, and the people in a part,
  are read from the org closure, which now carries each person's key and enabled flag (`dash.OrgClosure.DescendantKey`,
  `DescendantEnabled`, index `IX_DashOrgClosure_Part`): 0.1 s where it was 1 to 3 seconds a page at 210,000 people.
- **Ties are broken by name** in a few lists that sorted only by a number (License optimization's departments, an
  agent's people), so the same names show from one visit to the next. Before, people or departments with equal figures
  came back in whatever order SQL Server returned them.
- **The nightly refresh does more.** It now builds the totals above: in the lab, a nightly dashboard refresh took about 14 minutes (825 s) where it took about 2, and the first one after
  the upgrade, which builds them whole, about 35 minutes. They take about 18 GB more in the Copilot database at 160
  million interactions.

### Fixed

- **New joiners' CSV link answered 404** on a period with nobody licensed or hired; it now downloads an empty list.
- **The schema test's install over the previous release** copied only the installer and `sql\`; from 3.1.3 on the
  installer also loads `tools\RunLock.ps1`, so the first branch after 3.1.3 failed it. It copies `tools\` too.

### Known limits

- **Short of the goal.** The aim was every page under 2 s on a first visit at its slowest period and scope; 3.1.4 was
  released with 19 of 78 report pages over it, most only at long periods for the whole organization or the part of
  70,000 people (Costs and savings and Suite fit at every period): Oversharing hotspots 12.6 s, What to act on 8.2 s, Usage by license 7.9 s, Labeled content by unit 6.8 s,
  Sensitive content 6.5 s, Costs and savings 5.1 s, Access to labeled content 4.8 s, Security signals 4.2 s, Credit use
  3.6 s, Apps and agents 3.6 s, Board pack 3.5 s, Conversation depth 3.3 s, Models and controls 3.1 s, Suite fit 3.1 s, Budget
  and renewal 2.7 s, Working patterns 2.6 s, Overview 2.5 s, Agents costing credits 2.3 s, Rollout waves 2.3 s. What
  is left there reads the accessed resources (sites, labels and file types have no per-person totals yet), the suite
  holders by sign-in, or the license days for a part of the organization.
- **Measured with the query cache off.** Every visit was a first visit. With the cache on (the default), a page already
  built since the last data change opens from memory, and the 07:00 pre-cache builds the whole organization's pages at
  every period, as before.
- **Synthetic lab data on one server.** Two years of made-up records (160 million interactions, 210,000 people) on 8
  processors, SQL Server 2025 Enterprise Developer at MAXDOP 6; not the client's data or hardware. A database with fewer
  interactions, or a shorter history, is faster.
- **The totals answer the last two days the data can end on.** After midnight, before the next nightly refresh, a page
  whose period ends on a day they were not built for sums the days as 3.1.3 did: the same figures, at 3.1.3's speed.
- **Same figures, checked.** Every report page's text at 30 days, 730 days and All data, for the whole organization and a
  team, matched 3.1.3's on the lab, apart from rows tied on equal values coming back in a different order, which 3.1.3 did
  from one visit to the next too. The SQL integration test checks every new total against the same figure worked out
  from the rows under it. Not tested against the client's database.

## [3.1.3] - 2026-11-23

The weekly report becomes eight figures, the week only, with each one defined under the table and Users Enabled
counted from the two AD groups. Every count of people on the dashboard is of accounts enabled today, while
interaction totals keep everyone's use. Reports gain two-year and All data periods, each assumption behind a cost or
value names its source, and every page's wording was reviewed. A run that finds the database in use names the
session holding it, and the weekly report sends through the dashboard's mail server.

**Install over 3.1.2:**

1. Replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`,
   `CopilotWeeklyReport.settings.psd1` and `logs`); `tools\RunLock.ps1` is new and the others load it.
2. After step 3 and 4, name the users' AD domain and the two groups on the dashboard (Admin › Directory quality,
   *Where users and groups are read from*), or add `CopilotLicenseGroup` and `CopilotChatGroup` to
   `copilot-audit.settings.psd1` beside `TargetDomain`.
3. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once: it adds `audit.ReportGroupMember`,
   `audit.ReportGroupDay`, the setting `WeeklyReportGroupCount` and the new `bi.usp_WeeklyCopilotReport`, and grants
   the dashboard read access to the group counts; nothing in place is removed.
4. Deploy the dashboard package (`copilot-insights-v3.1.3.zip`). The Workbench worker does not change.
5. Before the next weekly report, check the dashboard's email (Admin › Email, *Send a test*) and that the job server
   reaches that server; then `SmtpServer`, `SmtpPort`, `SmtpUseSsl`, `SmtpUseDefaultCredentials`, `From` and
   `ChatEnabled` can be deleted from `CopilotWeeklyReport.settings.psd1`.

New defaults apply to new installs only (see Changed); an existing install keeps its values.

### Added

- **Two-year and All data periods.** Every report, the digests, extracts and the data API offer the last 730 days
  and *All data*, from the first day with data. All data stays all the data as more arrives.
- **Where each assumption comes from.** Leadership › How figures are calculated shows, for each price and
  assumption, the value it is installed with, why, and a link to the public page it rests on, marked *Published
  figure*, *Informed by a published figure* or *Estimate: no published figure*. Each figure's *How it is worked out*
  says the same under each assumption it uses. docs\DASHBOARD.md lists them all.
- **The users' AD domain, on the dashboard.** Admin › Directory quality › *Where users and groups are read from*
  names the domain users and groups are read from, and the weekly report's two groups. Every read of users or groups
  from AD goes to that domain: the nightly load of users, the groups that grant roles or mark non-human accounts,
  the report's groups, and the dashboard's lookup of who is signed in (which before fell back to the server's own
  domain when a sign-in name had none). For a dashboard or job server in another domain than the users. A value set
  there wins over `TargetDomain`, `CopilotLicenseGroup` and `CopilotChatGroup` in `copilot-audit.settings.psd1`, and
  the nightly run loads the directory when either names a domain.
- **The weekly report's AD groups.** The nightly AD load records the members of the groups named
  `CopilotLicenseGroup` and `CopilotChatGroup` (nested groups included) and each day's count, all members and enabled
  accounts (`audit.ReportGroupMember`, `audit.ReportGroupDay`).
- **Count everyone, or enabled accounts only, on the dashboard.** Admin › Alerts and digests › *Weekly Copilot
  report* chooses whether the two people rows count accounts enabled today only (the default) or everyone: every
  member of the groups in Users Enabled, and everyone who used Copilot in Active Users, disabled accounts and people
  who have left included. It shows each group's latest count. The nightly load keeps both counts, so the choice
  applies to every week already counted. `Send-CopilotWeeklyReport.ps1 -IncludeDisabled` counts everyone for one
  run, and `bi.usp_WeeklyCopilotReport @GroupCount = 'All'` in SQL.
- **Past weeks' M365 Copilot Users Enabled is estimated.** For weeks before the groups were first counted, it is the
  people holding a Microsoft 365 Copilot license on the week's last day, marked *ESTIMATED*; the workbook says, for
  each week, whether the figure is from the group or the licenses. Copilot Chat has no such history and stays blank.

### Changed

- **The weekly report is eight figures.** Users Enabled, Active Users, Number of actions taken and Security Alerts,
  for M365 Copilot (use with a license at the time) and Copilot Chat (use without one), for the week only. Actions
  taken are interactions, one per Copilot audit record, not sessions. Users Enabled is the two AD groups' count; the
  all-time columns and `ChatEnabled` are gone.
- **Each number is defined under the table.** A *Read this first* box says which rows count disabled accounts and
  people who have left, and a *What each number means* table defines all eight, naming the groups and the day they
  were counted; in the email, its text version and the workbook. By default Active Users counts accounts enabled
  today; actions taken and security alerts count every interaction, whoever made it, so they do not drop when
  someone leaves.
- **People are counted only while their account is enabled.** Every count of people on the dashboard (people, people
  using Copilot, license holders, adoption, ever active, returning, people per app, agent, unit and department) and
  every ranking of people by use counts only accounts enabled today in AD or Entra. A person disabled since, or gone
  from the directory, is left out: before, a count of people using Copilot included accounts since disabled.
  Interactions, prompts, sessions, signals, credits and cost still count everyone's use,
  and a breakdown's groups still add up to the total. Kept on purpose: Departures, licenses on disabled accounts and
  the other reclaim lists; security and compliance lists of the people involved in an incident; and seat counts,
  where a license on a disabled account is still paid for and is shown as *plus N on disabled accounts*.
- **"Premium licenses today" says when.** It is *Premium licenses*, held on the period's last day, with when the
  license list was last read. It was the holders on the last day with data, not today.
- **New defaults, from Microsoft's published figures:** minutes one interaction saves 6 (was 3, Microsoft's
  Copilot-assisted time for a search or for creating content); what an hour is worth 72 USD (was 50, the Microsoft 365
  Copilot impact report's default); minimum group size 10 (was 5, the Copilot dashboard's default); unused after 28
  days (was 30, the Copilot dashboard's window, and adoption's); Power Apps per app 10 USD (was 5: the 5 USD plan is no
  longer sold). New installs only: an existing install keeps its values, and How figures are calculated shows them as
  changed from the default.
- **Wording, page by page.** An adversarial review of every page: terms a reader could misread (interactions,
  prompts and sessions; active; adoption; Premium and Copilot Chat; signals; the period) are defined where they are
  used and named the same way everywhere, internal codes are explained or gone, and labels match their notes.

- **"Another run is using CopilotAudit now" names the holder.** The nightly run, the installer, the maintenance
  rebuilds, a load or CSV import run by hand and the dashboard installer's `-GrantDatabaseAccess` each stop when another
  holds the run lock. The message now adds the session that holds it: the program, the machine and the account, and
  whether it is working (let it finish) or idle and for how long, with the `KILL` a DBA would run to end it. Before, it
  said only that another run was using the database, and a query window left open in SQL Server Management Studio
  stopped every nightly run with nothing in the log to say what held it.
- **Without the permission to see it, the message says so.** Seeing another session needs VIEW SERVER PERFORMANCE
  STATE (SQL Server 2022 and later) or VIEW SERVER STATE (before): the message names the account and the permission a
  DBA would grant. The run is refused exactly as before; nothing else changes.
- **The weekly report sends through the dashboard's mail server.** It reads Admin › Email from the database: the way
  of sending, the server, port and security, the user name, the password (through `dash.usp_GetSecret`), whether the
  server's certificate is checked, and the From and Reply-To addresses. So a relay that needs a user name and password,
  such as Proofpoint, is set up once, in the dashboard, and nothing about it is in the report's settings or stored on
  the job server. It follows the dashboard's rules: the stored password is used only while the server, port,
  security, certificate check and user name are those it was typed in with, and Exchange Online signs in as the user
  name or else the From address. Before, the report had a relay of its own in its settings file and could sign in only
  as the task's Windows account, or not at all. The settings file's `SmtpServer`, `SmtpPort`, `SmtpUseSsl`,
  `SmtpUseDefaultCredentials` and `From` are no longer read; the log says so while they are there.

### Fixed

- **A load stopped by hand could end as failed.** After a stop (Ctrl+C, or the run asked to stop), a page download the
  stop cut short could end on an aborted connection rather than a cancellation, or a SQL write on a transient error it
  no longer retried; the engine took either for a fault, logged an ERROR and ended the run Faulted instead of stopped.
  It happened now and then, by timing. A stage that ends on any error after a stop is now logged as stopping, and the
  run ends stopped; the windows it left part-done are resumed by the next run, as before.

### Known limits

- Tested against SQL Server 2022 with made-up data: every dashboard page with the 30-day, 730-day and All data
  periods loads without an error; the weekly report's figures match independent queries with each group-count
  setting, and its estimate for past weeks matches the group count where both exist. Not tested on Windows: the
  weekly report's charts drawn for the email.
- The source links were checked by fetching about half of them; the Microsoft Learn, Azure, GitHub Docs, Forrester and
  OpenAI pages were confirmed only from search results, as the build environment could not open them. Microsoft
  moves pages: check a link before quoting it.
- The estimate of past weeks assumes the license group gives the license. Where licenses are also assigned directly,
  it counts those holders too.

- The nightly task's account usually lacks that permission, so the nightly log names the permission rather than the
  holder until a DBA grants it. A run started by an administrator shows the holder.
- Tested against SQL Server 2022: a holder working, a holder idle, no holder, and an account without the permission;
  the integration test checks the installer's, the maintenance tool's, the load's and the CSV import's refusals.
- The weekly report cannot use two of Admin › Email's choices, and says so instead of sending: TLS from the first byte
  (*Implicit*, port 465) and Exchange Online with OAuth. *Auto* on another port requires STARTTLS. The .NET mail client
  it uses signs in with LOGIN, NTLM or Kerberos, not PLAIN alone.
- Tested against SQL Server 2022 with the dashboard's settings and its encrypted password, and a test relay offering
  STARTTLS with a self-signed certificate and requiring a password: it signs in and delivers, with From and Reply-To
  from Admin › Email, when the certificate is not checked; it is refused when the certificate is checked, and stops with
  its message when email is off, the password was stored for another server, the security is Implicit or Exchange
  Online uses OAuth. Not tested on Windows or against Proofpoint itself.

## [3.1.2] - 2026-11-20

The weekly Copilot report: every Tuesday morning the job server emails the week that ended the Friday before, with
the table of M365 Copilot and Copilot Chat figures, two 13-week charts and an Excel workbook. Nothing else changes.

**Install over 3.1.1:** replace the scripts on the job server with this release's (keep `copilot-audit.settings.psd1`
and `logs`), and run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, or only
`sqlcmd -S <server> -d CopilotAudit -E -b -i .\sql\Create-WeeklyReport.sql`: either adds the table
`audit.WeeklyReportSend` and the procedure `bi.usp_WeeklyCopilotReport`; nothing in place changes. Then set up the
report as docs\WEEKLY-REPORT.md says (settings, `-Preview`, a test send, `tools\Register-CopilotWeeklyReport.ps1`).
The dashboard, the Workbench and the nightly run do not change: no new dashboard or worker package is needed. A server
that installed the 3.1.1 add-on (`copilot-weekly-report-3.1.1.zip`) already has the table and the procedure; it needs
only this release's `tools\Send-CopilotWeeklyReport.ps1`, since the add-on's copy sends its emails without the charts
(see Fixed).

### Added

- **The weekly Copilot report** (`tools\Send-CopilotWeeklyReport.ps1`, docs\WEEKLY-REPORT.md). For a Saturday-to-Friday
  week in the reporting time zone, and for all time since the data starts, in two columns: M365 Copilot (use made
  with a Copilot license) and Copilot Chat (use made without one).
  - **Number of Users Enabled**: Copilot license holders on the week's last day; for Copilot Chat, everyone seen in
    the audit log since the data starts (or, with `ChatEnabled = 'Unlicensed'`, those seen using it without a license).
  - **Active Users**: the dashboard's Active licensed users; for Copilot Chat, people who used it without a license.
  - **Number of actions taken**: prompts.
  - **Security Alerts**: the dashboard's Security signals (jailbreak attempts, prompt injections, blocked resources).
  - **Two charts** over the 13 weeks ending with it (`Weeks`): users enabled and active users as lines, actions taken
    as an area on a second axis, for Copilot Chat and for M365 Copilot. In the email as images; in the attached
    workbook as native Excel charts beside the table, every week's figures and how each is counted.
- **Sent on its own** (`tools\Register-CopilotWeeklyReport.ps1`): a task that runs every hour and sends each week once,
  on the first run after Tuesday 08:00 in the reporting time zone (`SendDay`, `SendTime`), through clock changes and
  after a server that was down. It waits up to `MaxWaitHours` (24) for the data to reach the Monday after the week, so
  records Purview delivers late are in, then sends with a note if it still has not. A send the relay refuses is tried
  again each hour, up to `MaxAttempts` (8). `-Preview` writes the email, charts and workbook to a folder and sends
  nothing; `-To` sends a test to one address without recording it.
- **`bi.usp_WeeklyCopilotReport`** (`sql\Create-WeeklyReport.sql`) returns the figures for any week, so they can be
  read in SQL Server Management Studio too; **`audit.WeeklyReportSend`** records each week sent or tried.

### Fixed

- **The 3.1.1 add-on's emails went without their charts** in Windows PowerShell 5.1, the shell its task runs in; the
  log said `Charts not drawn ... Cannot convert value "7/25" to type "System.Double"`. Windows PowerShell chose the
  chart library's number-only way of adding a point, so a week label could not go in. The points now go in as labels.

### Known limits

- The email's charts are drawn with the .NET Framework's chart library: the script runs in Windows PowerShell 5.1
  (`powershell.exe`), as its task does. In PowerShell 7 it sends without the charts and says so in its log.
- The figures come from the Copilot database, not the Microsoft 365 admin center, so they differ from its usage
  reports; they agree with the dashboard and the Power BI model.
- Tested against SQL Server 2022 with made-up data and a test mail server: the figures, the workbook, the email and
  its inline images, the send log, the wait for late data and the retry. On Windows, in Windows PowerShell 5.1: the
  preview, both charts and a test send with them inline. Not tested on Windows: the workbook in Windows PowerShell 5.1
  (ImportExcel was not installed there) and the scheduled task itself. Run `-Preview` first.
- Where a week's actions taken and its users enabled sit at the same height on their two scales, their value labels
  can overlap on the chart; each figure is also in the table and the workbook.

## [3.1.1] - 2026-11-17

The license line on the trend charts now ends on the same number as the Premium licenses headline beside it.

**Install over 3.1.0:** deploy the dashboard only (docs\BUILD-FROM-SOURCE.md, or `copilot-insights-v3.1.1.zip` with
`dashboard\Install-CopilotInsights.ps1 -PackagePath`) on each web server; it keeps the site's settings. Nothing in the
database, the scripts or the Workbench's worker changes. From an earlier release, the 3.1.0 notes below apply first.

### Changed

- **License lines end on the headline's number.** On Leadership › Overview, Adoption › Funnel and trend and Licensing › License inventory, the license line now runs to the period's last day, so it ends on the same number as the Premium licenses headline. Before, it stopped at the last whole week's Friday, a few days earlier, and the licenses assigned or removed in between read as a mismatch (4,812 in the headline against 4,790 on the chart, say). Licenses held are counted on a day, so a week not yet over cannot make that line dip; it is drawn for the license line alone, under the period's last day ("16 Nov"), and the other lines still stop at the last whole week. On a daily trend, the license line runs through the two days held back for late records, and the line under the chart says so.

### Known limits

- On a weekly chart the last point is spaced as a whole week, though it may be one to six days after the one before it.
  Where the axis has no room for both, the last whole week's label gives way to the period's last day.
- Forecasting's projection of license holders keeps stopping at the last whole week, where its forecast starts.
- Tested on the demo data, not the client's; IIS not tested (nothing in this change touches it).

## [3.1.0] - 2026-11-16

Every section of the menu now needs a grant. An administrator ticks the sections a person or group sees, laid out as
the menu is, in Admin › Access; a section nobody granted them is gone from their menu and refused, whatever their level.
Someone at level 7 with nothing granted sees nothing. The Restricted role of 3.0.3, never put to use, is withdrawn.

**Install over 3.0.3, 3.0.2 or 3.0.1:** disable the nightly task, replace the scripts on the job server with this
release's (keep `copilot-audit.settings.psd1` and `logs`), and run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard`
once: it adds the Sections and NamedPeople columns to `dash.RoleGrant` and `dash.AccessProfileRole` and the value
`Sections` to their role checks; nothing already granted changes. Enable the task again. Then deploy the dashboard
(docs\BUILD-FROM-SOURCE.md, or `copilot-insights-v3.1.0.zip` with `dashboard\Install-CopilotInsights.ps1 -PackagePath`)
on each web server; it keeps the site's settings. **From the moment it runs, Leadership, Regions, People, App owners,
Governance and the Workbench's Ownership and approvals and Ownership registry show only to people granted them**: right
after installing, open Admin › Access › *Who loses access*, and grant those sections to the groups that need them
(executives Leadership, line-of-business approvers Ownership and approvals). The roles granted before keep their
sections. The Workbench's worker has no change in behavior. From 3.0.1, the 3.0.2 notes below apply as well.

### Changed
- **Every section needs a grant.** Leadership, Adoption, Licensing, Security, Compliance, Agents, Enablement,
  Forecasting, Regions, People, App owners, Governance, and with the Workbench on its Ownership and approvals and
  Ownership registry: each shows only to someone a grant opens it to. Without one, the header is gone from the menu and
  the start page, and its reports, files, data API calls and digests are refused, the top of the organization
  included. Levels decide how much a granted section shows (levels 1 and 2 the whole organization, everyone else their
  own part, unless the grant says the whole organization), never whether it shows. Before, Leadership, Regions,
  People, App owners and Governance were open to everyone the dashboard let in, and anyone granted any role was let
  in to them at any level.
- **Admin › Access › Grant access,** in steps: who; a profile to start from; the sections they see, as boxes laid out
  like the menu, each with an information icon naming its reports and its lists that name people; their own team or
  the whole organization; the lists that name people; the other roles (Organization, Admin with its pages, the
  Workbench's work roles). Granting sections again replaces the choice and the message says what it was; *Change*
  beside a section grant opens it in the form. The persona roles (Adoption, Licensing, Security, Compliance, Agents,
  Enablement) are no longer offered: those granted keep opening their own section with its named lists (Licensing:
  Licensing and Forecasting).
- **Check someone's access** lists every section: whether they see it, how much of the organization, its named lists,
  and the grant, profile or group behind it.
- **Access profiles** take the same section boxes. The starters are now Executive, Agent program lead, License
  manager, Security reviewer, Champion and Dashboard operator, and with the Workbench on, Line-of-business owner.
- **Organization** opens no section by itself: it shows every section the holder is granted for the whole organization.
- **The Workbench's two everyday sections** need a grant, as every section does; the Governance and Governance operator
  roles and Admin open both. Its refused-page message says so. Seat figures on Insights' pages open the Ownership
  registry only for those who may open it.
- **The data API** asks for the section of each call: `usage`, `units` and `value` are Leadership's, `targets`
  Adoption's, `security` Security's, `license-pool` and `leavers` Licensing's, `license-actions` Forecasting's.
- **Digests:** a digest needs its section granted to the administrator who sets it up, sends or previews it
  (Leadership and Value: Leadership). The manager digest goes only to managers granted Leadership.
- **The start page** says *No access yet* to someone with nothing granted, with the administrators' names, and the
  start page and the "About these reports" panel mark the reports that name people as such (they named the role).
- **The demo** grants its administrators every section.

### Added
- **Who loses access** (Admin › Access): section by section, the people who saw one before 3.1.0 and whom no grant opens
  it to now, a list of them, and *Grant it to a group*, which opens the form with that section ticked. With the
  Workbench on, the people with Workbench work (a RACI role, seat admin or a delegation) who lack Ownership and
  approvals, whose task emails would open refused pages.
- **`-Task GrantRole -Sections`** (`tools\Invoke-CopilotMaintenance.ps1`), with `-NamedPeople` and `-WholeOrganization`;
  `-Task RevokeRole -Role Sections` removes them.
- **Schema:** `dash.RoleGrant` and `dash.AccessProfileRole` gain `Sections` (nullable) and `NamedPeople` (default 0),
  and their role checks take `Sections`. Nothing is dropped or narrowed.

### Removed
- **The Restricted role and See all reports (3.0.3),** never put to use: section grants do what it was for. The
  database still accepts the value `Restricted`, and nothing reads it.

### Known limits
- Power BI is not narrowed by sections: its Organization role reads the database as before.
- *Who loses access* and the manager digest read AD groups as the nightly directory load records them; *Who loses
  access* does not count grants to Entra groups (sign-in checks them), so a member of one may be listed and keep the
  section. The manager digest asks Microsoft Graph for Entra groups where it can.
- **Licensing › Chargeback's *Charged to no group*** still opens Leavers with a different count, as in 2.7.7.
- Not tested here: IIS, Entra sign-in with real groups, the Workbench with real approvers, the client's data.

## [3.0.3] - 2026-11-13

A role for a group that should see only some sections, and See all reports for those of them who see the whole
organization. Everything in 3.0.2 is included.

**Install over 3.0.2 (or 3.0.1):** disable the nightly task, replace the scripts on the job server with this release's
(keep `copilot-audit.settings.psd1` and `logs`), and run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard`
once: it widens the role checks on `dash.RoleGrant` and `dash.AccessProfileRole` to take the new role, and nothing
already granted changes. Enable the task again. Then deploy the dashboard from `copilot-insights-v3.0.3.zip` with
`dashboard\Install-CopilotInsights.ps1 -PackagePath` on each web server; it keeps the site's settings. The Workbench's
worker has no change. From 3.0.1, the 3.0.2 notes below apply as well.

### Added
- **The Restricted role,** for a group that should see only some sections. It narrows instead of opening: its holder
  sees Start, Leadership and the sections their other roles open, and nothing else. *Restricted* with *Agents* is Start,
  Leadership and Agents. Regions, People, App owners and Governance, which belong to no role, and the Workbench (unless
  they also hold a Workbench role or Admin) are gone from their menu, start page and links, and refused at their address
  with a page that says why. It never lets anyone past the dashboard's level limit on its own, widens nothing, and
  changes nothing for anyone who does not hold it. Admin › Access, access profiles and `-Task GrantRole` offer it.
  docs\OPERATIONS.md, *A group that sees only some sections*.
- **See all reports,** for a restricted person who sees the whole organization (the Organization role, level 1 or 2, or
  a persona role granted across the whole organization): under Start in the menu, it lifts the restriction for them
  until they choose *Show only my reports*. It never opens a section whose role they lack; each switch is audited; a
  cookie set by anyone else changes nothing.

### Changed
- **A review of the change** before release: the daily pre-cache's stand-in viewer, which holds every role, would have
  held Restricted too and skipped the unguarded sections (it leaves Restricted out); the seat figures on Leadership ›
  Copilot reservations and Licensing › Reservation holders linked a restricted viewer to Workbench pages they would be
  refused (no links for them now).

### Known limits
- The data API's aggregate calls (`usage`, `units`, `value`, `targets`) are Leadership's figures and stay open to a
  restricted viewer; Power BI and the emailed digests are not narrowed by the role.

## [3.0.2] - 2026-11-12

A fix release: the nightly load keeps loading when Microsoft marks audit searches failed that still have their
records, two settings for slow audit searches, and the side menu working again where a build server re-encoded the
scripts.

**Install over 3.0.1:** no schema change and no new setting is required. Disable the nightly task, replace the scripts
on the job server with this release's (keep `copilot-audit.settings.psd1` and `logs`), and enable the task again.
Deploy the dashboard from this release's `copilot-insights-v3.0.2.zip` with `dashboard\Install-CopilotInsights.ps1
-PackagePath` on each web server; it keeps the site's settings. The Workbench's worker has no change: leaving it at 3.0.1 is fine.
`Install-CopilotAudit.ps1` need not be run.

### Fixed
- **Purview searches marked failed that still have their records.** Since November 2026 some tenants' audit searches
  end `failed` although they found records, and the records still download. The loader retried and split such a
  window until it was written off, so nothing loaded for days. A failed search that reports records is now taken as
  complete and loaded (one over the record cap is split as usual), with a warning in the log. A search that failed
  with no records is retried as before, and the log and the window's `LastError` now carry Microsoft's whole answer.
- **The menu stopped folding when the scripts were re-encoded.** A copy of the source that reached a build server in
  another encoding turned a character in a regular expression of `site.js` into one the browser refused, and the
  whole script stopped on every page. The scripts now write such characters as `\u` escapes, and a test keeps their
  code plain ASCII.
- **`/workbench` on its own** was a page not found; it now opens the Workbench's Start page.

### Added
- **Audit search settings for the nightly run.** `AuditSearchTimeoutMinutes` (how long a search may run before it
  is submitted again, 240 by default) and `AuditSearchesInFlight` (8 by default) in the settings file reach every
  Purview load. The loader takes `-QueryTimeoutMinutes`. A value out of range (30 to 1440 minutes; 1 to 40 searches)
  stops the run at its start and names the setting, rather than failing the load's parameters. docs\OPERATIONS.md,
  *The pipeline*.

### Changed
- **An adversarial review of 3.0.2** found five issues, fixed before release with tests:
  - a search Microsoft marked failed that reported records but then refused to serve them (HTTP 400 or 403) stopped
    the whole load as a fatal error; such a window is now searched again, as a failed search was before;
  - a window loaded from a failed search left no trace once loaded; its `LastError` now keeps
    `loaded from a search Microsoft marked failed: ~N records reported, M loaded`, and the log warns when under 90% of
    the reported records loaded, with how to load those hours again (RUNBOOK section 8);
  - the log said *treating it as complete* for a failed search over the record cap, which is in fact split;
  - the two search settings were not described outside the runbook, and a value out of range failed the load with a
    parameter error that did not name the setting;
  - a test of the history run's steps (`tests\Test-Provisioning.ps1`) had been joined to the line before it and no
    longer ran.

## [3.0.1] - 2026-11-02

The rest of the 3.0.0 plan: one rule set for Copilot seats, Copilot Credits charged to the Workbench's lines of
business, a reporting view, and Finance's open seat questions as settings, so they no longer hold anything up.

**Install over 3.0.0:** rerun `Install-CopilotInsights.ps1 -GovernanceDatabase <name>` (with `-GrantDatabaseAccess`,
or the printed command for a DBA) so the Workbench database gets the new view and settings, and deploy the dashboard
and the worker from this release. No new package. Nothing changes where the Workbench is off.

### Added
- **One purchase gate and one seat rule set.** The purchase gate is one rule (`SeatPolicy.PurchaseGate`) for the
  Workbench and for Insights' leader-based register, with its share and baseline as seat settings
  (`Seats.PurchaseGatePercent`, 95; `Seats.GateBaselineUnassigned`). Leadership › Copilot reservations and Ownership
  registry › Copilot seats say the same gate, true-down and Finance sentences.
- **Finance's open seat choices are settings,** each with its default named on the pages: who pays for seats no line
  of business claims (`Seats.NoLobChargedTo`: a funding owner's code; empty, as before, a row of their own charged to
  no line of business), the rate per seat (`Seats.RatePerSeatMonth`, a placeholder) and when an increase takes effect
  (`Seats.IncreaseEffective`). The monthly draft charges no-LOB seats to the active funding owner named, as seats
  above its reservation (a row of its own when it has none); a code that names no active funding owner leaves them a
  row of their own, and the pages say so.
- **`rpt.vSeatReservationCurrent`** in the Workbench database: today's seats by line of business with the latest
  certified month's chargeback (one month for every row, so its amounts add up), for Power BI and Grafana through its
  reporting role, `gov_reader`.
- **`dash.LineOfBusinessName`** in the Copilot database: the Workbench's funding owners' codes and names, kept by the
  dashboard every quarter hour, so a month's credit snapshot keeps the names it had.

### Changed
- **Leadership › Credit chargeback,** with the Workbench on, charges each environment's credits to a Workbench funding
  owner: a route's Org ID is the funding owner's code, its name comes from there, a viewer of part of the organization
  sees the lines the Workbench's seat scope gives them, and an agent is misrouted when its environment's line is not the one
  whose tracking group holds its owner's seat. Off, it keeps the reservation register.
- **One person list.** The worker's directory read gives a person recorded without an Entra object ID the one
  Insights records for the same UPN: an enabled account with one object ID for it, and only if no other person here
  has it.
- **An adversarial review of 3.0.1** found 12 issues, fixed before release with tests: the tenant-wide gate shown to
  a viewer of one line of business, a no-LOB charge the pages promised but the draft did not make, the view mixing
  months, a credit viewer's lines not matching their seat scope, old wording, codes and setting names shown to
  non-administrators, snapshot names, the person link's cost and a reused UPN, uncached reads and a failed page when
  the Workbench database does not answer, and "1,136" read as no baseline.
- **`Test-FigureLinks.ps1 -ActAs`** checks the seat figures that open Workbench pages, as a test persona.

### Known limits
- As in 3.0.0, apart from the seat questions, which are now settings.

## [3.0.0] - 2026-11-02

Copilot Insights and the Governance Workbench are one product. The Workbench, where requests for Copilot workloads are
approved by the RACI matrix, funding owners, workloads, envelopes and Copilot seats are kept, and consumption events,
drift, recertification, exceptions and retirement are followed, is served by the dashboard under `/workbench`, in its
menu and its look, with the dashboard's sign-in and roles. It keeps its own database, with tamper-evident ledger tables
and row-level security, and a worker that runs as a Windows service. It is off until set up: a site that sets nothing
new works as 2.8.0 did, and the data Insights already holds is not moved or changed.

**Install over 2.8.0:** run `Install-CopilotAudit.ps1 -Dashboard` on the job server (role checks widened, one setting
added, all additive), then build and deploy the dashboard from this release on each web server (docs\BUILD-FROM-SOURCE.md).
The build needs these packages in the feed it uses, new in this release or at a new version:
`Microsoft.Data.SqlClient` 7.1.1, `Microsoft.Extensions.Http.Resilience` 10.11.0, `Microsoft.Extensions.Hosting` and
`Microsoft.Extensions.Hosting.WindowsServices` 10.0.14, and `Microsoft.Extensions.Http`, `.Options`,
`.Options.ConfigurationExtensions`, `.Configuration.Abstractions`, `.DependencyInjection.Abstractions` and
`.Logging.Abstractions` 10.0.14, with what they bring in. To turn the Workbench on, follow docs\DEPLOYMENT.md step 27:
`Install-CopilotInsights.ps1 -GovernanceDatabase CopilotGovernance` on every web server, and `-WorkerServer
-WorkerAccount` on one. It needs SQL Server 2022 or later for its database (the installer checks), a gMSA for the
worker, and the worker's app registration (governance\deploy\Deploy-Production.md).

### Added
- **The Governance Workbench, under `/workbench`.** Its 50 pages in five sections of the dashboard's menu: Ownership and
  approvals (start, my work, requests, a consumption problem, recertification, exceptions, retirement), Approval
  queues, Ownership registry (funding owners, workloads, envelopes, Copilot seats, services, control templates, cost
  centers, commercial, discovery), Governance operations (consumption events, drift and findings, sync and freshness,
  attestations, KPIs, the audit trail, seat chargeback) and Workbench settings (RACI, workflows, SLAs and escalation,
  notifications, Workbench roles, seat groups, integrations, the intake switch, wording). Every field has its (i) help;
  a refused page says why and who grants it. docs\GOVERNANCE-USER-GUIDE.md, docs\DASHBOARD.md.
- **Three roles for it in Admin › Access:** Governance (the central pages), GovernanceOperator (and the operator
  pages) and GovernanceAuditor (reports and the audit trail, read only); Admin opens its settings. They show no usage
  data, never pass the dashboard's level limit and never widen to the whole organization. Three starter access
  profiles: Governance team, Governance operator and Governance auditor. The work people do there (RACI positions,
  line-of-business seat admins, delegations) is still given in the Workbench. *Check someone's access* shows both.
- **Its worker as a Windows service** on one server (`-WorkerServer`), its ten jobs each under a SQL lock, and a daily
  ledger digest task. A release asset of its own: `copilot-governance-worker-vX.Y.Z.zip`, with its checksum.
- **One Copilot seat record.** With the Workbench on, Leadership › Copilot reservations and Licensing › Reservation
  holders show its seats by line of business (`core.SeatReservation`), each figure opening the Workbench page with the
  same number. Insights' own register (`dash.Reservation`, its rate and snapshots) keeps every row and column but is no
  longer edited, and the nightly snapshot adds nothing to it (`dash.Setting` *SeatModel*). Workbench settings › Seat
  groups offers its rows once, as each line of business's first reservation, for the FinOps lead to confirm.
- **Seat activity from Insights.** The seat read takes each person's last Copilot use from Insights' records
  (`dash.UserDay`) when it can read the Insights database, so inactive seats are judged on every loaded day and names
  are never hidden; otherwise, or when Insights' data is more than three days old, it reads Microsoft's usage report.
- **Housekeeping in the worker:** a daily retention job keeps 180 days of job runs and deliveries
  (`Retention.WorkerRecordDays`, at least 30), each job's last run and last success always; processed notices keep
  only their key, so a recurring notice is not sent twice. Ledger and audit tables are never touched.
- **A schema baseline for the Workbench database** (`tests\schema-baseline-governance.tsv`): from 3.0.0 it follows the
  same rule as the Copilot database, additive only.
- docs\GOVERNANCE-USER-GUIDE.md, GOVERNANCE-RUNBOOK.md, GOVERNANCE-DECISIONS.md, GOVERNANCE-TEST-ENVIRONMENT.md, and a
  Governance Workbench section in OPERATIONS.md, DASHBOARD.md, DEPLOYMENT.md (step 27) and SCHEMA.md.

### Changed
- `Install-CopilotInsights.ps1` supports `-WhatIf`, and takes `-GovernanceDatabase`, `-SiteUrl`, `-WorkerAccount`,
  `-WorkerServer`, `-WorkerPackagePath`, `-WorkerSettingsFile`, `-WorkerPath`, `-LedgerDigestPath`, `-LedgerDigestAt` and
  `-ProxyUrl`; without them it does what it did.
- `dash.RoleGrant` and `dash.AccessProfileRole` accept the three Workbench roles.
- A virtual directory named `workbench` is refused by the installer, as the other names of the site's own addresses are.
- The Workbench's database script checks the SQL Server certificate unless `-TrustServerCertificate` is given, as the
  dashboard's installer does.
- Under Entra sign-in with the Workbench on, the site asks for the operator's own token for the Power Platform
  inventory read, kept in the server's memory.

### Known limits
- **The Workbench on a real tenant and a real server.** Its worker service, the gMSA, the ledger digest task, the
  installer's new steps on IIS, ServiceNow, Teams and the Power Platform inventory were tested with stand-ins and the
  local test tenant only. Try it on a test server first.
- **One tenant.** On a site with several tenants the Workbench belongs to one (`Workbench:Tenant`, else the first).
- **Several web servers.** The operator's Power Platform token is kept per server: on another server they are asked to
  sign in again. Servers set up differently (one with the Workbench, one without) set the seat model in turn.
- **The worker's queue** keeps one small row per notice sent, and a notice whose handler stops the whole worker is
  tried again without end. A seat assigned directly with no license date in Entra waits `InactiveDays` before it can
  be proposed for reclaim.
- **Credit chargeback and Credit commitment** keep their environment routes; they do not use lines of business.
- **Licensing › Chargeback's *Charged to no group*** still opens Leavers with a different count, as in 2.7.7.

## [2.8.0] - 2026-10-28

Fewer grants to make by hand, and a second way in. A persona role can now be granted across the whole organization;
roles can be bundled into access profiles granted to groups as one, with a link to request each; grants can go to
Entra groups; and the dashboard can sign people in through Microsoft Entra ID instead of Windows. Windows sign-in stays
the default: a site that sets nothing new works exactly as before.

**Install over 2.7.7:** run `Install-CopilotAudit.ps1 -Dashboard` on the job server (three new tables and five new
columns, all additive), then build and deploy the dashboard from this release (docs\BUILD-FROM-SOURCE.md) on each web
server. The build needs these packages in the feed it uses, new in this release: `Microsoft.Identity.Web` 4.16.1,
`Azure.Identity` 1.21.0, `Azure.Extensions.AspNetCore.DataProtection.Blobs` 1.5.5,
`Azure.Extensions.AspNetCore.DataProtection.Keys` 1.6.5 and `Microsoft.ApplicationInsights.AspNetCore` 3.2.0, with
what they bring in. The next license tool run records each person's Entra object ID. To sign in through Entra ID, follow
docs\ENTRA-SIGN-IN.md; nothing else needs doing for Windows sign-in.

### Added
- **Admin › Access profiles.** A profile is a named bundle of roles, each with or without the whole organization, and
  Admin pages: grant it to a group, and whoever is in the group has the bundle; change it, and everyone who holds it has
  the change. The bundles people and groups hold today are offered as profiles in a click, optionally granted to their
  holders at once (their role-by-role grants are kept until removed), with four starters: Agent program lead, License
  manager, Security reviewer and Dashboard operator. Each profile can carry a request link, such as its Entra access
  package in My Access: anyone refused a page the profile would open is shown *Request <profile>*. Every change is
  audited with the profiles and their grants before and after; Power BI's *Organization* role counts Organization
  given through a profile.
- **A role across the whole organization.** Admin › Access › *Grant a role* has *Across the whole organization*: with a
  persona role (Adoption, Licensing, Security, Compliance, Agents, Enablement), that role's pages show the whole
  organization to its holder, where they showed the holder's own part. It widens that section only; the minimum group
  size and privacy mode apply as before.
- **Grants to Entra groups.** With the app registration in `Insights:Entra`, *Grant a role* and *Grant a profile* offer
  Entra groups by name. The grant keeps the group's object ID; membership, nested groups included, is checked through
  Microsoft Graph (`checkMemberGroups`, GroupMember.Read.All) at sign-in and kept ten minutes, whichever way people sign in.
- **Sign-in through Microsoft Entra ID** (`Insights:Authentication` = `Entra`; the IIS installer's `-Authentication
  Entra -EntraTenantId -EntraClientId -EntraCertificateThumbprint`). OpenID Connect with the authorization code and PKCE,
  a certificate or (on Azure) a managed identity as the app's credential, and *Sign out* in the header. A person is
  matched by their Entra object ID, then the on-premises SID the token can carry, then the UPN, which is refused when the
  directory records another account for that person. AD group grants keep working with Entra sign-in, from the members
  the nightly directory load records. An app role, `Insights.BootstrapAdmin`, makes administrators as
  `Insights:BootstrapAdmins` does. The data API takes a bearer token for the app's API. docs\ENTRA-SIGN-IN.md.
- **For Azure, off unless set:** the form keys in an Azure Storage blob protected with a Key Vault key
  (`Insights:DataProtection` = `Blob`), and Application Insights (`Insights:ApplicationInsightsConnectionString`).
- **The license tool records each person's Entra object ID** (`audit.CopilotLicense.EntraObjectId`, copied to
  `dash.Person.ObjectId` by the dashboard's refresh), with no new permission.

### Changed
- **Check someone's access** lists the roles that come through an access profile and through an Entra group (asked of
  Graph as the panel is drawn), and the sections the person sees across the whole organization.
- **The nightly directory load** also expands AD groups granted an access profile, and leaves Entra groups to the
  dashboard.
- **Admin has fifteen pages** to limit an administrator to, with Access profiles.

### Known limits
- **Entra ID was not tried against a real tenant.** Sign-in, the token's claims, the federated credential of a managed
  identity, Graph's answers for real groups, Key Vault, Blob Storage and Application Insights were built to Microsoft's
  documented contracts and tested with stand-ins only. Try it on a test site first, keeping a bootstrap administrator
  who can sign in with Windows on the production one.
- **Admin "view as"** (the plan's Phase 2) is not in this release.
- **The data API** keeps each viewer's own scope: a role across the whole organization widens that role's pages, not the API.
- **Licensing › Chargeback's *Charged to no group*** still opens Leavers with a different count, as in 2.7.7.

## [2.7.7] - 2026-10-28

A full rebuild of the report tables is fast again, no chart cuts a name short with "…", and Admin › Access ›
*Check someone's access* shows the roles a person holds through an AD group, not only those granted to them by name.

**Install over 2.7.6:** run `Install-CopilotAudit.ps1 -Dashboard` on the job server, as for 2.7.6 (the report procedure
`bi.usp_RefreshBi` changed; no table, column or view did), then build and deploy the dashboard from this release
(docs\BUILD-FROM-SOURCE.md) on each web server. The next nightly directory load records the members of every group
granted a role; until it has run, *Check someone's access* shows roles from Organization groups only.

### Changed
- **Check someone's access lists roles that come from groups.** Beside the roles granted to the account by name, it
  lists each role that reaches the person through an AD group, with the group's name, and covers them in what the
  person sees, whether they may open the dashboard and which Admin pages their Admin role covers. Before, it said
  "group grants are resolved when they sign in" and left the groups to be checked by hand. Group members are as of the
  nightly directory load; a group granted since then, or not found in AD, is named as having no members recorded.
- **The nightly directory load expands every group granted a role,** not only those granted Organization, into
  `audit.GroupMember` (`tools\Export-UsersWithHierarchy-ToSql.ps1`). Power BI's row-level security (`bi.OrgSecurity`)
  still gives the whole organization only to members of Organization groups.

### Fixed
- **A full rebuild of the report tables from empty takes 3.5 minutes on the demo, from 11** (211 s against 671 s, the
  demo built from 2.7.6 and from this release on the same PC): a month's accessed
  resources could be planned against a guess of one row from a small dimension, and then read the whole month's
  interactions once for every resource (about 3 billion rows). The month's interactions are now indexed by record,
  and a rebuild refreshes the small dimensions' statistics as each month adds to them.
- **A heatmap row name longer than its column wraps onto more lines** instead of being cut at 60 characters with "…";
  every row gets room for the most lines a name needs. Heatmaps whose names already fit draw as before.
- **A trend line whose name and value do not fit beside it** shows its value there and its name, whole, in the legend
  above the chart, as the forecast chart already did. Before, a long name was cut with "…". No chart cuts a name now.
- **Two packages with published vulnerabilities are updated:** `Microsoft.AspNetCore.Authentication.Negotiate`, the
  Windows sign-in, from 10.0.12 to 10.0.14 (GHSA-vrrp-6v32-2p8g, high), and `System.Security.Cryptography.Pkcs`, which
  it brought in at 10.0.0, now named at 10.0.14 (GHSA-846f-f764-76mx, high; GHSA-2fmv-rv2c-59x7, moderate). The build
  from source needs both versions in the package feed it uses.

### Known limits
- **Roles from groups were tested against the demo database and the SQL integration suite,** not against a real AD:
  nested groups, a group in a trusted domain and a large group were not tried with this release (the directory load's
  expansion is unchanged; only which groups it reads changed).
- **The rebuild's speed was measured on the demo,** not on the client's data. A rebuild over tables already filled
  took the same time with either release (105 s): the gain is in a rebuild whose small dimensions start empty.
- **Licensing › Chargeback's *Charged to no group* (61 on the demo) opens Leavers, which lists 57.** Chargeback also
  counts licensed accounts that are not in AD at all (guests, test and room accounts: 6 on the demo); Leavers lists
  disabled and departed accounts, and two disabled only in Entra. Unchanged from 2.7.6; those 6 are on the non-human
  accounts page.

## [2.7.6] - 2026-10-23

Ready for several web servers behind a load balancer, and for a virtual directory. The servers now share one report
cache through the database and build the pages once each morning between them; a load balancer has a health address to
probe; the site runs at an address such as https://apps.contoso.com/CopilotDashboard. Six pages that repeated others
are merged into the pages they repeated, a person's record charts their use, and an admin change is now audited in the
same transaction as the change, with what it changed. The nightly failure at License events is fixed.

**Install over 2.7.5:** run `Install-CopilotAudit.ps1 -Dashboard` (two new tables, `dash.QueryCacheShared` and
`dash.CacheGeneration`, a new column, `dash.AuditLog.Change`, and the wider `Operations` columns), then build and deploy
the dashboard from this release (docs\BUILD-FROM-SOURCE.md) on each web server. Nothing on the job server changes but
the scripts. Old addresses of the merged pages open the page that took them.

### Changed
- **Copilot on non-human accounts is one page,** listed in Licensing, Security and Compliance, where there were three
  copies; anyone with one of those roles opens it. `/security/non-human` and `/compliance/non-human` open it.
- **Agent inventory has *Shared* and *In production* views,** which were the pages Shared agents and Agents in
  production; `/agents/shared` and `/agents/production` open those views.
- **The Board pack takes in the Scorecard:** adoption split into Premium and free only, each unit one level down with
  its change, and a link to Value. `/leadership/scorecard` opens the Board pack.
- **Departments takes in the Leaderboard:** every department, division, country or office ranked against the period
  before, with the most improved; ranked by department, the change is a column of All departments rather than a second
  table of the same rows. `/adoption/leaderboard` opens Departments.
- **A report turned off before stays off.** In Admin › Reports shown, the non-human page is turned off section by
  section, as its three copies were, and the Scorecard, the Leaderboard, Shared agents and Agents in production are parts
  of the pages that took them, turned off as before: a switch set on 2.7.5 keeps its effect. The Board pack's units now
  show adoption only for a unit of at least the minimum group size of license holders.
- **Suite moves are no longer in the summaries.** The Costs and savings summary and What to act on no longer recommend
  moving people between E3, E5 and E7; Licensing › Suite fit still shows the analysis for whoever opens it.
- **A failure shows a reference, never the error's text,** to everyone, administrators included: "Not changed: it
  failed. Reference 3FA9C2: an administrator finds the details under it in the web server's log." The error, which can
  name servers, databases and accounts, is in the log under that reference. A refusal the dashboard makes itself (a
  value out of range, a line of a paste that does not read) still says what to correct.
- **The full reporting reference is attached to each release,** with both guides as Word documents
  (`REPORTING-REFERENCE.md`, `REPORTING-REFERENCE.docx`, `REPORTING.docx`). The repository keeps the reference's guide
  only, 1,459 lines where it held 18,256: Parts B and C were copies of `docs/SCHEMA.md` and of the scripts.
- **Code comments no longer carry release numbers** ("2.4.12: ", "(2.7.4)"): 974 comments in 172 files keep their
  explanation and drop the tag; CHANGELOG.md and the guides say when each thing came.

### Added
- **One report cache for every web server.** Each server keeps results in its own memory and, behind it, in the
  database: a page built on one server is fast on the others, a manager's part of the organization too, without session
  affinity. The morning build runs on one server at a time; the others wait for it and read what it kept. A result is
  kept under the data it was read from, so the nightly load or an administrator's change on any server makes every
  server read afresh, counted once the change commits. A result is shared only between servers running the same build,
  and only when it reads back as written; anything else stays on its server. A shared read or write waits at most two
  seconds on a lock, and old results are cleared 200 at a time, every half hour. Admin › Health shows what the servers
  share. `Insights:SharedQueryCache` (true) turns it off on a server.
- **`/healthz`, for a load balancer's probe:** `ok` when the server answers and reaches its (first tenant's) database,
  503 `unavailable` when it does not; GET or HEAD, over HTTP or HTTPS, no sign-in, nothing named. The installer lets that
  one address answer without Windows authentication.
- **A virtual directory.** `Install-CopilotInsights.ps1 -SiteName <site> -ApplicationPath /CopilotDashboard` installs
  the dashboard as an application inside an existing site, in an app pool and a folder of its own named after the path;
  every link, form, file and redirect carries the path. Behind a proxy other than IIS, `Insights:PathBase` sets it. The
  installer refuses a pool another site or application runs in, a folder holding files that are not the dashboard's, a
  path named as one of the dashboard's own addresses (`/admin`, `/agents`), and a run without `-ApplicationPath` on a
  site that holds the dashboard as an application.
- **A person's use over time** on their record: interactions and sessions a day (a week over 90 days), with links for
  7, 14, 30, 90, 180 and 365 days, days active and interactions a day active.
- **What an admin change changed.** An admin change and its audit row are written in one transaction: a change whose
  row cannot be written is not made. The row holds what was submitted (passwords, secrets, tokens, keys and webhook
  addresses masked, and any address's query, where a Teams or Logic Apps address keeps its signature) and the settings
  and role grants the change altered, before and after. Admin › Audit log shows it under *What changed*, as lines; its
  CSV has it as JSON. What runs long or reaches outside the database (a rebuild, retention, a test email or webhook,
  running the checks or an extract now, every tenant, the two uploads, taking a month again) is audited when it ends, as
  before, and a failure there says part of it may be done.
- **A test per audit loader against SQL Server:** each loader's operation set, taken from the nightly plan itself, is
  written where the loader records it (the backfill range, an incremental load and the CSV import) on a fresh schema.

### Fixed
- **The nightly stopped at License events** with "String or binary data would be truncated in table
  'audit.CopilotBackfillRange', column 'Operations'". 2.7.0 added the administrators' actions on agents to the
  license-event load, and its operation set, as recorded, grew from 382 to 485 characters, past the column's 400.
  `Operations` in audit.CopilotBackfillRange, audit.CopilotLoad and audit.CopilotCsvImport is now 2,000 characters,
  widened by the schema script every load runs first: deploying the scripts is enough, and the night resumes where it
  stopped. Until then, the same three `ALTER TABLE ... ALTER COLUMN Operations NVARCHAR(2000) NOT NULL` in the
  license-event database fix it by hand.
- **Adding a credit route** (Credit chargeback) left the list of routes as it was until the night's load: a write that
  returns a value was not counted as a change.
- **Copilot reservations with an empty register** showed every Microsoft 365 Copilot holder (17,886 at a client) under no
  listed leader, in red, with nothing to say why. It now says first that no organization is in the register yet, and
  where an administrator adds them and the rate.

### Known limits
- Three web servers were not run behind a load balancer here. Two dashboards on one database, side by side on this PC,
  gave the same 20 page views byte for byte as one without sharing, and the second built them in a quarter of the time;
  the morning lock was not raced between servers.
- The virtual directory was tried with `Insights:PathBase` under Kestrel, not with `-ApplicationPath` under IIS: the
  installer's new branch was not run on an IIS server. Bookmarks and email links from before need the path added.
- An adversarial review of the release found, and this release fixes: the webhook address unmasked in the audit record;
  running the checks now inside the change's transaction (a distributed-transaction error); reports turned off before
  the merge coming back; installer defaults that could share a pool or mirror over another site's folder; the shared
  cache's clean-up holding its table. Not changed: two admin changes saved in the same moment can deadlock, and one is
  then not made, with a reference; Admin › Email's SMTP failure text, shown to administrators, can name the mail server.
- Synthetic lab data, not the client's. Power BI Desktop: no `bi` view changed.
## [2.7.5] - 2026-10-21

A pass over the 250 headline figures that open nothing: the ones that name a group now open it, and two figures that
disagreed between pages say why. A page not set up now tells an administrator what is missing and where.

**Install over 2.7.4:** build and deploy the dashboard from this release (docs\BUILD-FROM-SOURCE.md). Nothing in the
database changes, and no script on the job server.

### Changed
- **Organization's Unit with the highest (lowest) adoption** opens that unit, as its name in the table does.
- **Departments' Department with the highest (lowest) adoption** opens the page on that department, and so does each
  department's bar and name in the table (the combined smaller departments aside), as Organization's units do.
- **Rollout waves' People without a license** opens Demand for licenses, which counts the same people, for every
  department. Its note says the Copilot Chat users it counts are the last 30 days' (Demand counts the period's).
- **Agent inventory without a workbook:** each agent's name opens Agent detail, as on every other list of agents.
- **Agents › Credits' suggestion** "see Licensing › Better with a license" is a link, for a viewer who may open it.
- **Chargeback's Used in the period** is now *Licenses used in the period*: the agent pages' figure of that name counts agents.

### Fixed
- **Credit chargeback, Credit commitment, Copilot reservations and Reservation holders, not set up,** said only to run
  Install-CopilotAudit.ps1 -Dashboard; a client that had run it on 2.7.4 saw the same line. An administrator is now told
  which tables are missing, in which database, and as which account: the install may have gone to another database, or
  the dashboard's account cannot see the tables (it then needs the CopilotInsightsApp role).
- **How figures are calculated › Suites** listed Microsoft 365 E5 three times, E7 three times and so on, each as
  "Microsoft 365 E5, a user a month": each row is one SKU the suite is sold under (SPE_E5, SPE_E5_NOPSTNCONF, the no-Teams
  edition), priced on its own. Each row now names its SKU.
- **Guests' Holding a Copilot license** counted 2 guests where Copilot on non-human accounts counted 1: an administrator
  had confirmed the other as a person. The figure now says how many were confirmed, and opens the guest breaches.
- **Countries and offices' Country with the highest adoption** could be a country of one license holder, or the
  combined smaller countries; both ends are now ranked among the countries large enough, as Departments and
  Organization rank theirs.

### Known limits
- The Leaderboard's Highest adoption and Most improved stay plain text. Linked to Departments, a team's ranked department
  was missing there: Departments combines it with a department of one, so no row describes one or two people.
- Five figures still open a related page that shows the detail in another month or unit, by design: Credit chargeback's
  Copilot Credits, Better with a license's Credits a month, Credit use's Billed by the admin center, Credit commitment's
  Drawn so far and Budget's Seats to renew.
- Agent inventory's list without a workbook, and Agents › Credits' suggestion link, were not seen on a page: the demo data
  has a workbook, and no agent whose users each cost more than a license. Tests check them.
- Synthetic lab data, not the client's. Power BI Desktop: no `bi` view changed.

## [2.7.4] - 2026-10-21

What a full review of every page and a stress test at 120 million interactions found, fixed: pages that rebuilt a view of
every person on each visit, queries that grouped every interaction by a name, tables with no download, summaries with no
headline, and two links that lost the whole-organization view. Measured on 120 million interactions and 210,000 people
(SQL Server Enterprise, MAXDOP 6, 8 processors), every report page served from the cache in 160 ms or less at 30, 90 and
365 days, and 25 users at once were served 685 pages a second, none slower than 0.23 s and none failed.

**Install over 2.7.3:** build and deploy the dashboard from this release (docs\BUILD-FROM-SOURCE.md). Nothing in the
database changes, and no script on the job server.

### Changed
- **Pages built over everyone are kept once worked out.** A stress test on 120 million interactions (210,000 people) found
  four pages at 0.55 to 0.75 s from cache with no query run: the cost model, the credit estimate and suite fit built an
  object for every person from rows already kept, on every visit. They are now kept under the data's stamp, the period,
  the part of the organization and the versions of the tables that change during the day. From cache at 120M: What to
  act on 0.70 s to 0.01 s, Costs and savings 0.6 s to 0.006 s, Credit use 0.6 s to 0.01 s, Suite fit 0.63 s to 0.14 s.
- **Counted per key, then named.** Apps and agents' most-used agents grouped every interaction by the agent's name with a
  distinct count of people: 13.7 s on a first visit for 90 days at 120M, now 1.6 s for the same rows. Its apps by week,
  Engagement's people per app, Compare two teams' apps, Working patterns' apps by hour and Sensitive content's labels over
  time are counted the same way; Sensitive content also reads its six sources together.
- **Ten more tables download as CSV**: Scorecard, Organization, Departments, New joiners, Targets, Drops and spikes,
  Labeled content by unit, Agents in use, Engagement and Apps.
- **Organization and Departments open with figures**: how many units or departments, and the highest and lowest adoption
  among those large enough to rank.
- Copilot on non-human accounts says *Name reads like an account* in its figure, as its filter and its list do.

### Fixed
- **Two whole-organization figures lost the whole organization when they linked.** Budget's *Seats to renew* and Credit
  commitment's *Drawn so far* are the tenant's on any team, but opened License optimization and Credit chargeback for the
  team shown. They now open them for the whole organization, as Costs and savings' links do.
- **Reservation holders, opened from the menu, only said to go and choose an organization elsewhere.** It now lists the
  organizations to choose from.

### Known limits
- **A first visit can still take seconds at 120M**, before the daily pre-cache or after the data changes: the median is
  0.37 s, but at 365 days Agents in use, Access to labeled content and Apps take 15 to 18 s, and a dozen pages 6 to 12 s.
  The 07:00 pre-cache builds every page at every period for the whole organization, so leaders meet them kept; a team's
  pages are kept from their first visit.
- **Measured on the lab's synthetic 120M data** on one 8-processor server, not the client's; Power BI Desktop was not
  opened (no `bi` view changed).

## [2.7.3] - 2026-10-21

The activity database's history no longer spends hours on a table nothing reads, and a database the installer
creates gets MAXDOP set for it. Then twenty passes over the dashboard: the slowest pages the first time they open,
figures that opened a page without their number, figures that said nothing of what they count, and the wording.

**Install over 2.7.2:** run `Install-CopilotAudit.ps1 -ActivityDatabase <name>` from this release; it replaces the merge
procedure. A history load already running finishes as it began. Then build and deploy the dashboard from this release
(docs\BUILD-FROM-SOURCE.md); nothing in its schema changes.

### Changed
- **Leadership › What to act on loads faster.** It read its six sources (the action counts, non-human accounts, units,
  targets, the cost figures and the security trend) one after another; it now reads them at the same time. On the demo
  data, a period not yet kept loads in 0.6–0.8 s instead of 0.9–1.2 s. Leadership › Overview, Organization and Apps
  and agents read their sources together in the same way.
- **Licensing › Swap list loads in a tenth of the time.** It read both sides (idle licenses and people wanting one)
  twice: once for the pairs and again for the four figures. One read now gives both; the figures are unchanged.
- **More pages read their sources together:** Security, Licensing, License overlap, Use cases and Scorecard. Their
  figures are unchanged; the gain shows on a large organization's data, where the reads overlap.
- **One separator between a section and its page.** Screens, mail and tips wrote both "Admin > Targets" and
  "Admin › Value names"; all now use ›, as the guides do.
- **Leadership › Apps and agents opens with figures:** interactions, the share in Copilot Chat and the share through
  an agent. Overview's Interactions opens it, and now finds the same number there.
- **Pages that were slowest the first time they open** (the demo data, a period not yet kept; the figures are unchanged,
  each compared with the previous build):
  - Governance › Copilot governance: 0.6–2.2 s to 0.25–0.45 s. Its seven reads start together, and Copilot by product
    classifies each person, app and agent once instead of every interaction.
  - Licensing › Credit use: 2.1–2.5 s to 0.25–0.3 s. The credit estimate grouped the interactions two ways at once
    with a distinct count, which read them twice and spooled them; one pass to a row per person and agent now gives
    the same rows. Agents costing credits, License for credits and Pay-as-you-go read the same estimate.
  - Enablement › Training effect: 1.1–1.8 s to 0.2–0.4 s, counting each person's active days in one range join on the
    day instead of two lookups a person.
  - Governance › AI apps, Apps and Enablement read their sources together; Enablement builds its population of
    licensed or active people once instead of three times.
- **Every headline figure says what it counts.** 41 figures on 17 pages had a label and a value and nothing else; each
  now has a note on the card or behind its information icon, and a test fails a new figure added without one.
- **Power users** (Enablement) and **Managers using Copilot** (Workforce) open the page that lists them.
- **Countries and offices' Highest and Lowest adoption** now say *Country with the highest (lowest) adoption*, beside
  the leaderboard's group of the same name.
- **Setup messages say who does what, the same way:** "An administrator sets this up by running
  Install-CopilotAudit.ps1 -Dashboard from <release> or later." Four told the reader to install a schema, one named an
  internal SQL file.

### Added
- **The installer sets MAXDOP on each database it creates**: the SQL Server's logical processors less two (at least 1),
  as a database-scoped configuration, so a large history's shred and the nightly refresh run in parallel and leave the
  server room. `-MaxDop <n>` sets it on every database it installs, existing ones included; `-MaxDop 0` leaves them
  all as they are. A database that exists keeps its own setting unless `-MaxDop` is given. Reading the processor count
  needs VIEW SERVER STATE; without it the installer says so and sets nothing.
- **`tools/dev/ui/Test-FigureLinks.ps1`**: opens the page behind each headline figure that is a link and checks it
  shows the same number, at as many periods as given. Part of the release checklist in `tools/dev/README.md`. On the
  demo data: 264 linked figures at six periods, none missing from its page; 26 lead on purpose to a related page in
  another month or unit (a month's credits to the people who used them) and are listed in the script.

### Fixed
- **An activity database's history spent hours building a table nothing reads.** Its `-Finalize` shredded every record's
  JSON into `audit.CopilotInteraction`, the Copilot reporting table, as a Copilot database's does. Nothing in the activity
  database reads that table: its records are shredded into their own tables by `audit.usp_ShredActivity`, which follows.
  At the client, 32 million records parsed at about 2 million an hour, which added roughly 16 hours to the history load.
  An activity database (one with `audit.usp_ShredActivity`) now leaves the table empty, at `-Finalize` and in each
  night's merge. The Copilot and license-event databases are unchanged.
- **Headline figures that opened a page without their number** (the rule since 2.6.7 is that a figure opens a page
  showing it):
  - Adoption's *Have started*, a share, opened the list of those who have not. That list's own count is now a figure
    of its own, from the same query, and carries the link.
  - Sensitive content's *People* counted those whose use touched labeled content; the list it opens also holds people
    only blocked from content (1,902 against 1,903 on the demo data). Both now count the same people, and the figure
    says so. *Blocked from content* now opens Security, whose *Blocked resources* is the same number.
  - Security's *Jailbreak attempts* and *Prompt injection detected* opened the flags of all three signals; each now
    opens the flags of its own kind.
  - Agents › Agents costing credits summed its estimate by agent, a few credits from Credit use's total that it opens;
    it now totals from people, as Credit use does.
- **Two chart labels left the chart on a phone:** a heatmap's row names (Drops and spikes) and a forecast line's end
  label (Forecast).
- **Licensing › Chargeback lost the licenses on disabled or missing accounts.** Its groups are enabled accounts found in
  the directory, so a license held by anyone else was paid for and charged to no group, and the page's total fell short
  of the licenses held (2,657 against 2,718 on the demo data). A figure, *Charged to no group*, now shows them with
  their monthly cost and opens Licensing › Leavers, which lists the same accounts. The total beside it is now named
  *Licenses charged to groups*.

### Known limits
- **Page times are the demo data's** (456,000 interactions on one SQL Server with 8 processors), cold, with no
  pre-cache. Each query rewritten for speed returns the same rows as before on the demo (compared in SQL and on the
  page at 7 to 365 days); the times at the client's 120 million interactions are not measured.
- **Not run at the client.** The activity shred's skip is proven by the SQL integration test and the source checks,
  not on the 32-million-record history; MAXDOP is set only on databases the installer creates, and only where its
  login holds VIEW SERVER STATE.
- **Power BI Desktop was not opened.** `powerbi/generate_model.py` writes the same model as 2.7.2; no `bi` view changed.
- Five figures lead on purpose to a related page that shows another month or unit (a month's credits to the people
  who used them, the seats to renew to the right size); `tools/dev/ui/Test-FigureLinks.ps1` lists them.

## [2.7.2] - 2026-10-20

Copilot Credits charged to each line of business, and a prepaid credit commitment tracked against its use: the
measurement a two-path Copilot Credit operating model (LoB Consumption and Enterprise Shared) and a Copilot Credit
Pre-Purchase Plan (P3) need.

**Install over 2.7.1:** run `Install-CopilotAudit.ps1 -Dashboard` from this release. It adds three tables
(`dash.CreditRoute`, `dash.CreditChargeSnapshot`, `dash.CreditCommitment`), one procedure and two settings; nothing else in
the schema changes. Then route the environments and record the commitment (docs\OPERATIONS.md, Copilot Credit chargeback
and commitment).

### Added
- **Leadership › Credit chargeback.**
  - Each line of business's Copilot Credits a month, by the path its environments are routed to: LoB Productivity, LoB
    Business Application, or Innovation. Enterprise Shared, and credits from environments not yet routed, are shown apart.
  - Each environment's credits, prepaid and pay-as-you-go, with what is charged at the charge rate and what Microsoft
    billed.
  - Exceptions: environments with no route, routes naming an Org ID not in Copilot reservations, and agents built by one
    line of business in another's environment.
  - Month-end snapshots: every complete month not yet kept, once the consumption report reaches its last day; never
    rewritten, except when an administrator takes a month again after routing its environments (audited).
  - For administrators: the routing register (one row at a time, or pasted from a spreadsheet, all checked first) and the
    charge rate.
- **Forecasting › Credit commitment.** A prepaid commitment such as the P3:
  - drawn, remaining and the burn rate;
  - when it runs out at that rate, or what it leaves unused;
  - drawn against an even plan;
  - the environments and lines of business drawing most.

  It is an estimate from the consumption report until Microsoft's applied figure is loaded.
- **An alert** when the commitment runs out, or is projected to, more than 30 days before its term ends, or to leave more
  than 30 days' worth unused, a commitment nothing draws on included (`CreditCommitmentAlertDays`, set on the page). It goes
  to `AlertLicensingTo`, once a week while it lasts. Terms may not overlap.
- Every figure on both pages says how it is worked out. Credit use, Agents costing credits, Copilot reservations and Costs
  and savings link to them. The charge rate and the warning days are in the assumptions register.

### Changed
- **The license cost of a period is whole calendar months** (Value and time saved, Board pack, the return on license
  cost). A period charges the calendar months whose last day falls inside it, each at the license price for everyone who
  held a license on at least one day of that month. So every figure is a multiple of the price (18, never 17.75 or 18.35),
  and the last 30 days charge one month. A period under a month charges none and shows no return. It was each day held
  at a 365th of a year. On the demo the 30-, 90- and 180-day costs move by +3.5%, +0.6% and −4.9%.
- Costs and savings no longer suggests buying Copilot Credit packs for metered credits while a commitment is in force:
  they draw on what is already paid for.
- The license pool alert names products, not part numbers.

### Fixed
- The operations guide said the activity database's history covered three record types; it covers those in
  `ActivityRecordTypes`, four by default.

### Known limits
- **Not run against the client's tenant.** An environment is matched to its route by the name the consumption report
  gives it. A billing policy that spans environments is entered on each of them.
- **The commitment's draw is an estimate**: the metered credits × what one credit draws. Microsoft's applied figure is
  in Azure Cost Management, which this release does not load.
- The wrong-environment check needs the agent inventory (its environment and owner) and a reservation register whose
  leaders cover the owners.

## [2.7.1] - 2026-10-20

The last three items of 2.7.0's usability pass: one renewal figure, product names in place of part numbers, and the
bridge from licenses bought to licenses held.

**Install over 2.7.0:** run `Install-CopilotAudit.ps1` from this release. It adds one table (`dash.SkuName`) and names
four app codes; nothing else in the schema changes.

### Fixed
- **Licenses on disabled accounts counted people whose Copilot comes only with a suite.** The check for
  `dash.CopilotSuiteOnly` looked for a table, and it is a view, so the leavers never left those people out. Their
  Copilot cannot be taken off alone. The check now finds views as well as tables.
- **Budget and renewal and License optimization disagreed on the seats to renew** by hundreds of seats. Budget took
  today's seats less revocations and leavers; Optimize took a forecast with a fixed 10% margin. Both now use one figure:
  - the licensed people forecast to use Copilot each week in 13 weeks, or the last 30 days' users if there are more;
  - plus the spare share kept on purpose (*Spare seats kept unassigned*, as Costs and savings and License pool use it);
  - plus the heavy Copilot Chat users with no license.

  Budget's *Seats to renew* is that figure less the people who use Copilot only through a suite. It opens License
  optimization.

### Added
- **License inventory › From licenses bought to licenses held**:
  - the add-on licenses bought, less those not assigned;
  - plus the people who hold Copilot only through a suite;
  - plus the rest of the difference;
  - to the people licensed today.

  It says which count Chargeback and Copilot reservations use.
- **Product names for licenses.** Pages say *Microsoft 365 E5*, not `SPE_E5`. This covers License inventory, Unused
  licenses, Pay-as-you-go, Overlap, License pool (with the part number beside it) and the Licensing digest.
  - The install brings Microsoft's names for 35 common licenses.
  - **Admin › Value names › License product names** names the rest, or renames one, and is kept on every install.
- **Names for the app codes Copilot Chat records** (BizChat, Office, OfficeCopilotSearchAnswer, Edge), on the pages that
  showed the codes: Leadership › Apps and agents, Working patterns, Compare two teams and the Person record.

### Changed
- Chargeback groups by *Employee type*, not `EmployeeType`. Suite prices are labeled by the suite's name alone, without
  its part-number pattern.

## [2.7.0] - 2026-10-20

An adversarial review of 2.6.7 and 2.6.8, and its fixes; usability from three people's walk through the dashboard; and
four more of Purview's records with the same app registration: administrators' actions on agents, Teams meeting AI
notes, data loss prevention matches where asked for, and Copilot by product.

To upgrade from 2.6.9: with the nightly task disabled, replace the job server's scripts, run
`Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` (with `-ActivityDatabase <name>` where there is one) once,
then install the dashboard package over the one in place and enable the task again. The installer adds two tables to
the Copilot database (`audit.ActivityUserDay`, `audit.DlpDay`) and one to the activity database (`audit.DlpMatch`);
nothing existing changes. From the next night, the license-event load also asks for the seven agent-management
operations, and the activity load for `TeamCopilotInteraction`: both from that night on. To load data loss prevention
matches, add `ComplianceDLPSharePoint` and `ComplianceDLPExchange` (and `DLPEndpoint` for devices) to
`ActivityRecordTypes` in the settings, beside the four defaults.

### Fixed (the review of 2.6.7 and 2.6.8)
- **Month-end snapshots showed the whole bank to every leader** on Leadership › Copilot reservations; they are now the
  viewer's organizations only, as a snapshot opened shows them. **Licensing › Reservation holders** is the viewer's part
  of the organization too: a Licensing holder of part of it listed every organization's people.
- **A changed reservation was counted twice**: a new row for an organization left its old one open, and the two were
  summed. A new row now ends the organization's open row the day before it starts; *End* ends a row on a day; a row that
  would overlap one starting on or after it is refused.
- **A pasted register was not all or nothing**: a bad line after good ones left the good ones added and the screen and
  audit log saying *Not changed*. Every line is now checked first (a quoted field may hold commas; a first line that is
  a row is not taken for the header), and the lines are added in one transaction. A database error in any admin
  change is now audited and said.
- **The month-end snapshot** waited for nothing: it is now taken once the licenses reach two days past the month end (a
  license change can reach Purview a day late), only when a reservation is in effect that day (a register entered ahead
  kept snapshots of the pools alone, for good), in one transaction, and not after a load the delete guard refused.
- **The reconciliation and purchase gate counted Copilot Studio's licenses and suites with Copilot** as add-on seats;
  they count the add-on only, as Costs and savings does.
- A leader who has left or whose account is disabled is now an exception (*Leader not in the directory*): the history
  of every user kept them as present. Removing a reservation or a rate is audited with what it was; a rate replaced says
  what it was before. Privacy mode names no leader. Obligations round half away from zero, so rows add up to the total;
  a rate shows as entered. Licenses on disabled accounts counts only those an organization counts.
- **The review of 2.7.0's own additions, before release:**
  - A new reservation row with an end date, inside a row that runs past it, is refused. Adding it ended the longer row
    the day before and left the organization with no reservation once the short one ended.
  - A rate takes at most two decimals, as it is kept.
  - *End on* has a field of its own and its own tip.
  - *Makers* on Build and publish no longer counts administrators who blocked or deployed an agent.
  - Who did an administrator's action is named only with the whole organization in view, since the panel is the organization's.
  - A field's tip is its page's where the same field name is used on several pages: App categories, digests' scope
    and the contracts' start had another page's text.
  - Copilot in Edge counts AppHost *Bing*, which is how Microsoft records Copilot in the Edge browser.

### Added
- **An information icon on every field of every form**: a setting's own description (without its release number), or
  a tip written for the field: the price list's volume price, Dataverse capacity, spare share and *bought for capacity*,
  the reservation register's fields, the resource map, targets, contracts, mail and alerts.
- **Agents › Build and publish › What administrators did to agents**: agents blocked, unblocked, deployed to people,
  removed, deleted or changed in the Microsoft 365 admin center, and the tenant's agent settings changed
  (`CopilotAgentManagement`), loaded with the license events in the same searches. Who did it: for the Agents role.
- **Teams meeting AI notes** (`TeamCopilotInteraction`), loaded by the activity database: the people using it beside
  Power BI and Power Apps on **Apps**, for any part of the organization (`audit.ActivityUserDay`).
- **Data loss prevention matches**, where the activity database is asked for the DLP record types: on **Compliance ›
  Sensitive content**, matches by workload over time and by policy, with those undone: overridden, no longer matching,
  or reported as a false positive (`audit.DlpMatch`, `audit.DlpDay`). Counts only: no file or message is named. Only a
  record that matched a policy is kept: a device's `DLPEndpoint` records also carry its ordinary file activity, audited
  with no rule matched, and those are left out; an endpoint's match is read from its `PolicyMatchInfo`.
- **Governance › Models and controls › Copilot by product**: Microsoft 365 Copilot, Copilot Studio's and other agents,
  Security Copilot, Copilot in Fabric and Power BI, and Copilot in Edge and Bing, from the app each interaction names.
- **How figures are calculated › Copilot's cost a month, five ways**: what each of the five pages' Copilot cost counts,
  and which to quote for what.
- **Admin › Health › Next certificate to expire**, at the top.
- **Governance › AI apps beyond Copilot**: the Foundry accounts billed in the period with no call recorded.

### Changed
- Wording that ties figures counted different ways: *Unused for 30 days* (no use at all) against *Revoke* (no licensed
  use); the two train lists; *Revoke and reassign* (no new cost) against the Upgrade list (new licenses); billable
  against bought on Copilot reservations; the purchase gate against the spare seats. Plain words for the reservation
  figures. **Credit use** leads with what the admin center billed. A suite move to train shows what is at stake, apart
  from the savings. Admin labels: the Copilot price *after discount*, the pay-as-you-go cost with its currency, the
  Fabric discount *as a fraction*, *Idle after* for the Power Platform and AI accounts. Health no longer says no report
  reads the GitHub and Foundry tables.

### Known limits
- **Not run against the client's tenant.** The agent-management records' agent fields (`AgentId`, `AgentName`), Teams
  AI notes' and the DLP records' fields are read as Microsoft documents them; an endpoint match's `PolicyMatchInfo` is
  not yet seen in real records. Each record is kept whole: correct the shred and read them again.
- **The DLP record types are not loaded by default**: their volume is the tenant's every match. The record type for
  DLP of Microsoft 365 Copilot prompts is not documented yet.
- **Copilot by product groups by the app named**, not by each record's app identity, which bi does not keep: a product
  whose records name an app this does not know is counted as Microsoft 365 Copilot.
- The usability pass's remaining items are not in this release: product names in place of SKU part numbers, one
  renewal figure for Budget and renewal and License optimization, and the License inventory's bridge from bought to held.

## [2.6.9] - 2026-10-19

AI apps beyond Copilot, Power BI and Power Apps from the audit log, one place for every assumption, and savings that are
real. An optional **activity database** loads three more Purview record types with the same app registration and no new
permission: calls to Azure AI Foundry and Azure OpenAI from the organization's own apps (`ConnectedAIAppInteraction`),
Power BI and Power Apps activity. **Governance › AI apps beyond Copilot** shows the first; the other two fill who used
Power BI and Power Apps for Costs and savings and Suite fit, which needed a CSV before. **Leadership › How figures are
calculated** lists every price and assumption a figure rests on and where it is set, and every money figure says how
it is worked out, with *Change it* for administrators. Seat-cut savings now count the volume price, the Dataverse
capacity the seats bring, and the seats kept spare on purpose.

To upgrade from 2.6.8: with the nightly task disabled, replace the job server's scripts, run
`Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, then install the dashboard package over the one in
place and enable the task again. The installer adds two tables, a function and a procedure to the Copilot database
(`audit.AIAppUserDay`, `audit.AIAppResource`, `audit.fnAIAppResourceGuess`, `audit.usp_RollupActivity`), six columns to
`dash.CostPrice` (volume price, Dataverse capacity a seat, spare share, bought for capacity; Power Apps Premium seeded at
12 from 2,000 seats) and two settings (`SpareSeatPercent`, 10; `PaygInteractionCost`, 0.12, which was a default in code);
nothing existing changes. Then, on Admin › Targets and assumptions, mark the licenses bought for capacity or the volume
price, and check the spare share. For the activity database, see *Added*.

### Added
- **The activity database** (optional; `docs/OPERATIONS.md`, *AI apps, Power BI and Power Apps*):
  - `Invoke-CopilotAuditBackfill.ps1 -RecordTypes` loads whole Purview record types; a database records them as
    `rt:<type>`, so it is never mixed with operations. Record-type searches are submitted to Graph's beta endpoint, whose
    list of record types has the newer ones.
  - `Install-CopilotAudit.ps1 -ActivityDatabase CopilotActivity` creates and installs it (`audit.AIAppCall`,
    `audit.PlatformActivity`, `audit.usp_ShredActivity`); it must be on the Copilot database's instance.
    `tools\Install-CopilotJobServer.ps1 -ActivityDatabase` saves it in the settings.
  - `Invoke-CopilotPipeline.ps1 -ActivityHistory` loads its history alone (180 days), finalized, shredded and rolled up;
    Copilot interactions are not loaded again. The nightly run then loads it after the Copilot load and rolls it up;
    both steps are optional and fail nothing else. `ActivityRecordTypes` in the settings replaces the three types.
  - `tools\Update-ActivityRollup.ps1` (`audit.usp_RollupActivity`) copies what the dashboard shows into the Copilot
    database, cutting days in the reporting time zone: AI app calls by day, resource, app, subscription and caller; the
    resources seen; and Power BI and Power Apps last active and active days in 30 (`audit.PowerPlatformUserActivity`,
    each product's rows replaced only when the activity database holds records of it).
- **Governance › AI apps beyond Copilot**: calls, conversations, resources, the share of calls without a user identity
  (an app calling with its own key), people (counted from the minimum group size, never named) and failures; calls over
  time with and without a person's identity; by line of business and environment; each resource with its Azure cost
  where the Foundry loader runs; departments calling with their own identity; and, for administrators, the resource
  map (line of business, environment and owner, guessed from names like `retail-prod-aif-0147` until set).
- **Leadership › How figures are calculated**: every price and assumption (49 on the demo) with its value, the
  figures that use it, who last changed it or *As installed*, and *Change it* for an administrator who may set it,
  which opens the page at the field; prices that disagree (the Copilot price in Access against the reservation rate
  in force and the contracts' price); and how each kind of figure is worked out.
- **How it is worked out**, under every money figure: on Costs and savings' tiles, Chargeback, License optimization,
  Budget and renewal, Rollout waves, License action outcomes, Fading use, Better with a license, Better on
  pay-as-you-go, Swap list, Credit use (the credit formula with its rates, and the token formula), Agents costing
  credits, Suite fit, Value and time saved and Copilot reservations: the formula with its values, then each assumption
  with its value and, for an administrator, *Change it*.
- **Prices that disagree** are said at the top of Costs and savings.

### Changed
- **Seat cuts are counted at what they really save** (Costs and savings):
  - **Spare seats kept on purpose** are not a saving: *Spare seats kept unassigned* (10% of those bought) for the
    Copilot add-on and every license, and a license's own share on its price row. 754 unassigned Copilot seats of
    18,640 are within the spare; nothing to cut.
  - **Bought for capacity or the volume price**: a price row's switch; its unassigned and idle seats are never money
    back (Power Apps Premium bought to 2,000 seats for its Dataverse capacity).
  - **The volume price**: the spend counts it, and a cut under it counts every seat going back to the list price, or
    stops at it where crossing it would save less.
  - **The Dataverse capacity a seat brings**: a cut that gives up more than the tenant has spare is less the add-on
    capacity it would need; without the capacity loaded, the saving is Low confidence and says it was not checked.
  - The monthly spend trend counts the volume price too.
- Chargeback's *Bought, not assigned* says what is beyond the seats kept spare.
- The installed settings include the pay-as-you-go cost of an interaction (0.12), which the pages assumed when unset.

### Fixed
- `Install-CopilotAudit.ps1 -ReportingTimeZone 'Eastern Standard Time'` on new, empty databases recorded nothing, as Eastern is the
  zone a database with none reads; the next install with no zone named then gave them the server's own zone (UTC on a
  server set to UTC). The zone named is now always recorded.

### Known limits
- **Not run against the client's tenant.** The three record types' fields are read as Microsoft documents them and as
  the client's two sample records showed (`AppIdentity`, `CopilotEventData.Contexts`, `Messages`, `ThreadId`,
  `AccessedResources`; Power BI's `ItemName` and `WorkSpaceName`; Power Apps' `AdditionalInfo`); the application name
  and subscription are read from three likely places each. Where one is named differently, correct the shred and read
  every record again (`EXEC audit.usp_ShredActivity;`): the records are kept whole. Submitting record-type searches to
  beta is untested against the live service; the stand-in accepts both endpoints.
- **Calls without a user identity cannot be tied to a person**, only to a resource and subscription.
- **The Dataverse check needs the capacity loaded** (`PowerPlatformCapacityDay`, by CSV until the Power Platform
  permission arrives). Fabric capacity, Copilot Credits and flow runs still come from CSV exports.
- Line of business and environment are guessed from resource names until an administrator sets them.

## [2.6.8] - 2026-10-19

Microsoft 365 Copilot reservations and chargeback: **Leadership › Copilot reservations** sets each line of business's
reserved seats against the add-on licenses its people hold, and shows what that bills, as the client's reservation
policy defines it: reserved, allocated, unused, over, billable, utilization and the monthly and remaining obligation by
organization, the reconciliation with the license pool, the purchase gate, exceptions to clear, and month-end snapshots
kept as they were. It is the current operational state, never certified; certification, adjustments, OIM intent and
the December close follow in later releases.

To upgrade from 2.6.7: with the nightly task disabled, replace the job server's scripts (the pipeline now keeps the
month-end snapshot), run `Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, then install the dashboard
package over the one in place and enable the task again. The installer adds four tables (`dash.Reservation`,
`dash.ReservationRate`, `dash.TechnologyAllocation`, `dash.ReservationSnapshot`), the function
`dash.fnReservationMember`, the procedure `dash.usp_TakeReservationSnapshot` and two settings; nothing existing
changes. Then, on Leadership › Copilot reservations, an administrator pastes the reservation register (Org ID,
organization, leader's sign-in, reserved, from), adds the rate (18 a license a month for 30 less 40%), sets the
purchase-gate baseline, and approves the Technology-funded accounts. The first snapshot is kept the next night.

### Added
- **Leadership › Copilot reservations.** For leaders, each seeing the organizations led from inside their part of the
  organization; the whole-organization view and the Licensing role see all.
  - A state line first: *Current operational state, not certified*, the day of the licenses read, and that billable
    licenses follow the policy's rule pending Finance's confirmation; or, for a snapshot, *Operational, not certified*
    and the day it was kept.
  - Figures: reserved; Entra allocated (the Microsoft 365 Copilot add-on); unused reserved capacity (the sum of
    MAX(reserved − allocated, 0) by organization); allocation over reservation (the sum of MAX(allocated − reserved,
    0)); billable (reserved plus allocation over reservation); the monthly obligation (billable times the rate in force)
    and the remaining obligation (the months left in the year); add-on holders under no listed leader; the
    Technology-funded pool. Without a rate the obligations read *Pending Finance Decision*.
  - One row for each organization: Org ID, leader, cost center, reserved, allocated, unused, over, billable,
    utilization (N/A with nothing reserved), status (*Within*, *At* or *Over reservation*, *No reservation*, *Data
    exception*) and its monthly obligation, then those under no listed leader, the Technology pool and the total.
  - **Reconciliation and purchase gate**, for the whole organization: the add-on licenses bought, assigned and
    unassigned; the holders as counted here, and the difference to reconcile; the unused reserved capacity beside the
    unassigned inventory; and the purchase gate (no purchase until 95% of the baseline's unassigned licenses are
    assigned: at 1,136, 1,079, leaving a buffer of 57).
  - **Exceptions**: leaders not in the directory, a leader on two organizations, holders under no listed leader,
    non-human-looking accounts not in the Technology register, Technology allocations past their review date, licenses
    on disabled or departed accounts, and no rate in force; each with what to do and where.
  - **Month-end snapshots**, each kept once by the nightly run and never rewritten, with *View* to show one as it was.
  - For administrators: the **reservation register** (one at a time, or pasted from a spreadsheet, all checked before
    any is added), the **rate** by effective date, the **purchase gate**, and the **Technology-funded register**
    (account, category, accountable owner, approval reference, from and review dates). Every change is audited.
- **Licensing › Reservation holders**: the people an organization's allocated licenses count, those under no listed
  leader, or the Technology pool, with manager, licensed since and last use. For the Licensing role.
- `dash.usp_TakeReservationSnapshot`, run by the nightly pipeline after the licenses are read (a failure is logged and
  fails nothing), and `dash.fnReservationMember`.

### Known limits
- **Who counts where is a default**: an organization's people are everyone under its leader in the org chart, and a
  person under two listed leaders counts with the nearer one. A persistent chargeback hierarchy from another source, and
  cost-center mapping beyond the register's column, are not read.
- **Billable follows the policy's MAX(reserved, allocated) rule**, labeled pending Finance confirmation: the
  reserved-capacity proposal would bill on reservations alone. The purchase gate counts unassigned inventory; which pool
  it should count is Finance's to decide, and the unused reserved capacity is shown beside it.
- **Not yet built**: OIM approved intent, certification and sign-off, adjustments with approval lineage, recovery and
  overlap, true-down credits and new-reservation charges, the December close and the January chargeback output, and
  the masking of named users by role. Snapshots use the org chart of the night they were kept.
- **Tested on the demo database** (5,000 people, 15 reservations) and the SQL integration suite, not on the client's
  register or tenant.
- **A full bi rebuild can still take minutes on one month**, as in 2.6.6 and 2.6.7: its fix follows in its own release.

## [2.6.7] - 2026-10-19

A headline figure now opens a page that shows the same number, or has no link: a check that followed every linked
figure on the 77 report pages, for the whole organization and for a team, found figures opening pages that counted
another way. *Unused for 30 days* is counted one way on the three pages that show it, and Engagement's *Need a nudge*
opens the people it counts.

To upgrade from 2.6.6: install the dashboard package over the one in place. Nothing in the database changes; the job
server's scripts are as 2.6.6 had them.

### Fixed
- **Engagement's *Need a nudge* opened the power users**: People by engagement shows one segment, Power unless one is
  chosen, and the figure chose none. It now opens *Need a nudge* there, the one-off and not-started people together with
  the protected levels left out, as the figure counts them (692 in the demo: 168 and 524).
- ***Unused for 30 days* counts as Unused licenses lists it**, on Licensing and on Forecasting › License optimization:
  someone licensed fewer than the inactive days ago is not yet a candidate to reclaim (524 against a list of 515 in the
  demo). On License optimization the figure, *Who they are* and the reassign card open that list, and the department
  table counts the same way.
- **Licensing's *Licenses in use* counts every idle license**: those held by the protected levels counted as in use.
  It now has no link: it is a share, not a list.
- **Leadership's *Active in the last 7 days*** was described as a share of Premium license holders; it counts everyone
  who used Copilot, licensed or not, and now says so.

### Changed
- **Headline figures open the page that shows them**:
  - Licenses (Board pack), Premium license holders (Scorecard) and Licenses held (License optimization) open Licensing,
    which shows the licenses held today; License pool counts the Copilot add-on's seats, which is fewer.
  - Adoption on Leadership, the Board pack and the Scorecard opens Adoption. Usage by license counts enabled accounts
    only (80.6% for 80.4% in the demo).
  - People using Copilot opens Use ranking, for those with the Licensing role; for anyone else it has no link.
  - Chargeback's Licenses held opens Usage by license, which shows the same number.
  - On the agent lists, *Not used in the period* opens the same list showing only those.
- **Figures counted another way than any list have no link**: Chargeback's unused spend (the period's, by its own
  rule), and the agent lists' shared and in production (counted within the page's own list and filters).

### Known limits
- **The links are checked against the demo**, at whole organization and for one team, signed in with every role and
  with the Licensing role taken away; the unit tests check the links in the code, not the numbers. Four figures open
  what they are derived from rather than the same number: Have started (a share) its complement, credits billed their
  cost, and interactions their breakdown or the people behind them.
- **A full bi rebuild can still take minutes on one month**, as in 2.6.6: the fix follows in its own release.

## [2.6.6] - 2026-10-19

One page for the whole AI and automation bill: **Leadership › Costs and savings** shows what Microsoft 365 Copilot,
Copilot Studio's credits, Fabric with Copilot in Power BI, Power BI, Power Automate, Power Apps with Dataverse, GitHub
Copilot and Foundry cost a month, what of it can be saved, and what it returns, with the savings ranked by what they
are worth and each figure leading to the people or resources behind it. Two Licensing pages go with it:
**Suite fit**, for E3, E5 and E7, where a saving is a move down or training rather than a license taken back, and
**Credit use**, an estimate of Copilot Credits and tokens by person, which the agent credit pages now share. Six new
tables hold the Fabric and Power Platform sources, loaded from their own exports; the demo company grows to 5,000
people, with its agents, guests, service accounts and a realistic six months of that spend.

To upgrade from 2.6.5: with the nightly task disabled, replace the job server's scripts, run
`Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, then install the dashboard package over the one in
place and enable the task again. The installer adds six tables (`audit.FabricCapacityDay`, `audit.FabricWorkloadDay`,
`audit.PowerAutomateFlow`, `audit.PowerPlatformUserActivity`, `audit.PowerPlatformCapacityDay`,
`audit.PowerPlatformCreditDay`), the price list `dash.CostPrice`, the suite list `dash.CostSuite`, the column
`audit.LicenseSku.CopilotInSuite`, the views `dash.CopilotSuiteOnly` and `dash.CopilotSuiteHolder`, and ten settings;
nothing existing changes and nothing is rebuilt. The next license lookup marks the suites with Copilot inside. The page
shows Microsoft 365 Copilot, and GitHub Copilot and Foundry where their loaders run, from the first visit. Load the
Fabric and Power Platform exports with `tools\Import-CostCsv.ps1` to add their areas, and put your agreement's prices,
suites and credit rates in Admin › Targets and assumptions.
### Added
- **Leadership › Costs and savings.** For whole-organization viewers and the Licensing role.
  - Laid out as a dashboard, the most important first and the cards two to a row, so it reads in about two screens;
    from 390 pixels wide to 1920, in the light theme and the dark.
  - *The headline:* one sentence (the spend, its return, and what taking the savings would do), then five tiles: the
    spend a month and a year with its last six months, the savings found with their share of the spend, the value
    delivered (time saved at the hourly cost, in hours and in people's working time), the return on the spend as a
    dial marked where it would be once the savings are taken, and what this dashboard's license exports have saved.
  - *Savings to take:* every saving the rules find, ranked by what it saves a month: the three largest with their
    evidence and what to do, the next seven as rows with theirs behind an information icon, any more behind a
    button, each linked to the page with the detail where there is one; and a CSV of them all. Beside them,
    *Savings by confidence* (High: the data shows it; Medium: it follows from a change you make; Low: it rests on a
    price or a discount) and *Where the money goes* (a ring of the areas' shares).
  - *Every area, side by side:* each area's spend, a bar whose hatched end is the part that can be saved, its last
    six months, the savings, the value and the return; how each was worked out behind its information icon.
  - *Grow the return* (people to train, heavy free users to license, failing flows, throttled capacity) beside
    *Copilot in Power BI* (its return, share of the capacity, cost, requests and cost a request); then *Spend by
    month* for the last six whole months beside *What this is built from* (the sources loaded and not).
  - The rules: Copilot licenses unused, on disabled accounts, or better on pay-as-you-go (the same rules as the
    Licensing pages, protected levels respected); Copilot Credits past the packs that would cost less as packs, and
    packs unused; Fabric capacities idle, oversized (peaks under 45%), better reserved or paused at weekends, and
    throttled; Power BI, Power Automate and Power Apps licenses unused in 30 days (a Power Automate holder who owns a
    premium flow that ran counts as using it); Process licenses on flows that run under 100 times a month; Dataverse
    capacity over the entitlement; GitHub Copilot seats idle; a Foundry account that cost money and answered nothing.
  - Every figure a month: licenses held now at their price, and each usage source's last 30 days. A cached load
    takes about 30 ms on the 5,000-person demo; the page has no team filter, as the spend is the tenant's.
- **Six tables for the new sources** (`Create-CopilotExternalUsageSchema.sql`), each filled from its source's own
  export, no API permission needed: Fabric capacity days (the Capacity Metrics app, with the capacity's cost), Fabric
  workload days (Copilot in Power BI is a workload of its own), the cloud flow inventory, who used Power BI, Power
  Apps, Power Automate and Copilot Studio, Dataverse capacity, and Copilot Credits.
- **`tools\Import-CostCsv.ps1`** loads a CSV into any of them, by the table's own column names: adds and replaces
  by each row's key, reads dates and numbers the same whatever the machine's language, leaves out and counts a row
  whose key cannot be read, keeps the last of a repeated key, names headings it has no column for, and with
  `-Replace` makes the file the whole table, held by the delete guard (`CostImportMaxDropPercent`).
- **Prices and assumptions** in Admin › Targets and assumptions › *Costs and savings*: the price of each license
  and unit (`dash.CostPrice`, seeded with list prices in USD), the Fabric reservation discount (41%), the minutes a
  flow run and a Copilot in Power BI request save (3), and the days after which a seat, license or AI account is
  idle (30).
- **The demo company has 5,000 people** (`New-InsightsDemo.ps1 -People`, 400 to 5,200; 2,317 before), and
  `New-InsightsDemoCosts.sql` gives it six months of spend for every rule to find: three Fabric capacities (a
  reserved production F128 throttled at month end with Copilot in Power BI growing on it, an oversized development
  F64 on pay-as-you-go idle at weekends, an idle sandbox), Power Platform licenses with a share unused, 921 flows,
  Dataverse over its database and log entitlement, Copilot Credits outgrowing their packs, 384 GitHub Copilot seats
  with a fifth idle, and a provisioned Foundry deployment nobody has called in five weeks. Names stay unique, and the
  first 2,317 people are who they were.

- **Suites: E3, E5 and E7.** Saving on a license is seldom revoking it once suites are in play, so the dashboard now
  knows them (`dash.CostSuite`: Microsoft 365 and Office 365 E3, E5 and E7, their price, and what each includes).
  - *Licensing › Suite fit*, a new page: each holder with the suite that would serve them, from their Copilot and
    Power BI use. E7 with no Copilot use to E5 (Medium); with light use, train first; with regular use, E5 and the
    add-on where cheaper (Low). E5 with no Power BI use to E3, with it to E3 and Power BI Pro where cheaper (Low,
    and only with security, compliance and telephony's agreement). Copies held beside a suite to drop (High), and
    suites on disabled accounts (Medium). Each move names what the data cannot see and must be checked first.
  - *Costs and savings*: none of a suite's price is counted as AI spend, nor Copilot or Power BI Pro inside it;
    a standalone one on a suite's holder is a saving (High); seats bought and assigned to nobody are a saving
    (Medium), the spend being the seats bought; and a *Suites* card shows what the suites include and the moves to
    review, outside the AI savings.
  - Copilot inside E7 licenses its holders on every page (the license lookup's `-CopilotSuiteSku`), is never on a
    list to revoke (`dash.CopilotSuiteOnly`), and a move from the add-on to E7 keeps them licensed through it.
  - Admin › Targets and assumptions › *Suites*: each suite's price, what it includes, and on or off.

- **Licensing › Credit use**: Copilot Credits, and tokens, by person, estimated from the audit log, since Microsoft
  reports neither per person. Every agent (Copilot Studio, Copilot Studio lite, SharePoint) and every use that bills:
  an agent used without a license, or in a Copilot Studio channel; more where it read work data or called another
  agent. For a credit policy: people by credits a month, what a cap a person would touch, the departments and agents
  that bill most, and the unlicensed people costing more than a license. Tokens are a rough figure for sizing. The
  rates are Admin › Targets and assumptions › *Credit estimate*'s (Microsoft's list rates by default).

- **From the headline to the detail.** On Costs and savings each tile, area, confidence, saving and suite move
  leads to what it is made of: each area has its own view (`?area=`), with every saving and risk in it, its six
  months, a table of what it is made of (capacities, licenses bought and assigned, flows, accounts, seats) and the
  reports that name the people; a confidence lists its savings alone. A report's headline figure can now link to
  its detail (`Kpi.Href`), and Leadership's overview, What to act on and the section start pages do.
  A link is shown only where the viewer may open its page (`InsightsPage.Open`, the menu's own test): a leader
  without the Licensing role sees the figures, and no link to the lists that name people.
  Leadership › What to act on lists the savings found and the suite moves to review, for those who may see them.
- **Suite seats bought and assigned to nobody** are a move to review (E3, E5 and E7), and Licensing › Credit use
  shows the credits the admin center billed beside its estimate.

### Changed
- **Every report's heading is shorter**: the title and who the page is for on one line, what it helps with and what
  to do on the next, and less space around them and the filter bar, so the figures start about 100 pixels higher. *Helps you* and *Do* stay whole, side by side where they fit.
- **A chart of six points draws all six labels**: the one before the last was left out wherever every point had
  room for its own (every month chart, every short trend).
- **The license pool's Copilot seats are the add-on's**: a suite with Copilot inside (E7) is shown as such and is
  never counted, assigned or removed as the add-on, by any page or export.
- **Copilot held only inside a suite stays off the add-on's lists**: the License pool's *Used in the last 30 days*,
  *Licenses on disabled accounts* and the train list leave out E7 holders without the add-on. Suite fit reclaims a
  leaver's suite and lists the E7 holders to train.
- **Links from Costs and savings open the whole organization**, as the page itself counts it, and only to pages the
  viewer may open. Unassigned suite seats, and Credit use's comparison with what the admin center billed, are shown
  only where the whole organization is: both are the tenant's.
- **Agents costing credits and Better with a license use Credit use's estimate**: credits an answer, more where it read
  work data or called another agent, at the rates in Admin › Targets and assumptions, instead of a flat price an
  interaction, so the three pages give one figure. An unknown license status is no longer taken for none, and Copilot
  Chat without an agent, which is free, is no longer counted as metered. Agents costing credits shows credits and their
  cost apart. Better on pay-as-you-go still prices a licensed person's use an interaction at a time.
- **Build and publish names every agent's owner the agents pages know**: the agent inventory's, else the one set in
  Admin, where it read only Admin's.
- **A license held twice is counted once, the same way, on both pages**: an add-on beside the suite that covers it,
  for enabled people outside the protected levels, the Copilot add-on only when the revoke list does not take it already.
- **The demo keeps levels 1 to 3 off the revoke and train lists**, not 1 to 5: with five levels, the default kept
  the whole demo company off them and left those pages empty. A real install's setting is unchanged.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.
- **The new sources are loaded from exports, by hand or on a schedule you set**: no loader calls the Fabric or Power
  Platform APIs yet. Each export has to be shaped to the table's headings (OPERATIONS.md lists them).
- **Prices are list prices in USD** until set; licenses with part numbers not in the price list are left out of the
  spend. Check `audit.LicenseSku` for your tenant's part numbers.
- **Value is counted only where it is measured** (Copilot, flows, Copilot in Power BI), at minutes per use that are
  assumptions; GitHub Copilot, Foundry and the licenses without usage show no value, so the return errs low.
- **Tested on the demo database and the SQL integration suite only**, not against a real tenant's exports.
- **The credit estimate is only as good as its rates**: credits an answer, for grounding and for an agent action are
  set in Admin, not read from Microsoft, and a classic, scripted answer costs less than counted. Where the admin
  center's consumption export is loaded, Credit use shows the two side by side: bring the rates near it.
- **A full bi rebuild can take minutes on one month** (`bi.usp_RefreshBi`'s accessed-resource insert, a plan chosen
  on statistics taken while the dimensions were nearly empty): seen on the demo, 12 minutes instead of under one. A
  nightly refresh reads a few days. The fix follows in its own release.
- **Not tried in Power BI Desktop**: the Power BI model is unchanged (`generate_model.py` writes it as 2.6.5 had it), and was not refreshed against the demo.

## [2.6.5] - 2026-10-14

A delete guard on every load that empties a table and fills it again, each with its own percentage; and the release
no longer carries third-party modules or the NuGet package list.

To upgrade from 2.6.4: with the nightly task disabled, replace the job server's scripts and enable the task again.
Nothing in the databases changes, and the dashboard is the same as 2.6.4's (installing its package again is harmless).
**The offline zip is gone**: before replacing the scripts, keep the `Modules` folder beside them, or fill it again from
your own feed (`Microsoft.Graph.Authentication`, `ImportExcel`, and `PnP.PowerShell` for a workbook on SharePoint
Online). From the first night, each guarded load compares with what the table holds, at 15% unless the settings say
otherwise: a night whose source really did shrink by more is refused, and is let through once with `-AllowDrop`.

### Added
- **The delete guard.** Five loads replace a whole table each run. Each now counts what it read against what the
  table holds, before it deletes anything, and refuses a load that is more than its percentage smaller: 10,000 rows
  last night and 8,000 tonight is 20% fewer, refused at 15. The table keeps the last good load, so a source that
  answered with part of its rows (an AD query cut short, a workbook saved half-filled, an API that returned one page)
  can no longer empty the reports. A first load, a load that grows or stays level, and a drop of exactly the
  percentage go ahead.

  | Load | What it replaces | Setting |
  |---|---|---|
  | Agent workbook, `tools\Import-AgentWorkbook.ps1` | Each sheet's table, and the agent inventory read from them. Every sheet is checked before any is replaced, and the whole workbook is refused if one fails. | `AgentWorkbookMaxDropPercent` |
  | User directory from AD, `tools\Export-UsersWithHierarchy-ToSql.ps1` | `audit.UserDirectory` | `UserDirectoryMaxDropPercent` |
  | Licenses from Graph, `tools\Update-CopilotAuditEnrichment.ps1` | `audit.UserLicenseSku`. Nothing about the people is written when it is refused; the license pool still is. | `LicenseMaxDropPercent` |
  | GitHub Copilot, `tools\Import-GitHubCopilotUsage.ps1` | `audit.GitHubCopilotSeat`, for the scope. Usage and cost still load; the run ends *Partial*. | `GitHubSeatMaxDropPercent` |
  | Foundry, `tools\Import-FoundryUsage.ps1` | `audit.FoundryDeployment`, per subscription. Usage and cost still load; the run ends *Partial*. | `FoundryDeploymentMaxDropPercent` |

  - **Each percentage is its own**, 15 by default, set in `copilot-audit.settings.psd1` as a number from 0 to 100; 0
    turns that guard off. The nightly run passes each loader its own. Each loader also takes `-MaxDropPercent` for one
    run, and `-AllowDrop` to let a real drop through once.
  - **A refusal does not stop the night.** The workbook, directory and license loaders end with exit code 3 when
    refused. The nightly run records it on the step, says in its log that the table kept its last good load, and goes
    on: the license events and interactions still load. The run ends *Succeeded*, and its detail on Admin › Health ›
    *Pipeline runs* names each refused step with the guard's reason. Any other failure still stops the run.
  - **The reason names** the table, both counts, the drop, the limit and the setting. The workbook's refusal is also
    on its own Health panel, as a failed run; GitHub's and Foundry's in their runs' detail.
  - The other loads only add or update rows, or rebuild from what is already in the database, and the dashboard's
    uploads only add, so none of them needs a guard.
  - `tools\DropGuard.ps1` holds the rule; `tests\Test-DropGuard.ps1` tests it, and the SQL integration test runs the
    workbook, directory, license and seat guards against a database.
  - `tests\Test-Workflows.ps1` now also fails on a workflow step joined to the line before it, and on a blank line
    inside a command continued with `\`: GitHub reports either only as a workflow that never ran.

### Fixed
- **A workbook sheet with one column failed the agent workbook load** ("[System.Char] does not contain a method named
  'Replace'"): PowerShell gives a single column's name as a string, not a list, and the loader took its first letter
  as the column. A sheet such as `AgentsInProd` with only `AgentId` now loads. Found by the 2.6.5 tests.

### Removed
- **The offline zip of bundled PowerShell modules** (`copilot-audit-backfill-vX.Y.Z-offline-win-x64.zip`, with
  `Microsoft.Graph.Authentication` and `ImportExcel`). The release has the source zip and the dashboard package, each
  with its checksum, and the two reporting guides. The modules come from the PowerShell Gallery or your own feed;
  `tools\Save-CopilotAuditModules.ps1` still saves them into a `Modules` folder beside the scripts, at the tested
  versions, signatures and hashes checked, and the scripts still look there first.
- **The NuGet package list** in `docs/BUILD-FROM-SOURCE.md`, with the test that kept it, and the guide's section on
  building from a copied folder of packages. A build restores from nuget.org or your own feed; the guide says how to
  name a feed. The prebuilt dashboard package is unchanged.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- **The guard has no minimum.** A table of a few rows trips it with one removal (4 Foundry deployments to 3 is 25%).
  Raise that loader's setting, or set it to 0, where small numbers are normal.
- **A refused license run still writes the license pool**, which is replaced whole too but holds one row a SKU; it
  is not guarded.
- **Not tested against a real directory, workbook or API.** The guards ran against a database with stand-ins for
  Excel, Graph and the GitHub writer, and the nightly run's handling of exit code 3 was tested on its own step
  runner, not in a whole night.

## [2.6.4] - 2026-10-13

An administrator can be limited to some of the fourteen Admin pages; Agents › Agent inventory filters on where an
agent was made; and a new guide to compiling the dashboard yourself, with the NuGet packages a build needs.

This is not the 2.6.4 published on 2026-10-10 and withdrawn the next day. That build gave chosen Admin pages through a
role of its own, Persona; this one limits the Admin role itself. A database that build was installed over is carried
across by the installer (see *To upgrade*).

To upgrade from 2.6.3: with the nightly task disabled, replace the job server's scripts, run
`Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, then install the dashboard package over the one in
place and enable the task again. The installer adds one column, `dash.RoleGrant.Pages`, which takes NULL. Nothing is
rebuilt and no figure changes. Every Admin grant in place stays a full administrator. Where the withdrawn build left
Persona grants, each becomes an Admin grant limited to the same pages, unless the same person or group already holds
Admin, which stands. A 2.6.4 dashboard over a database not yet upgraded works: every Admin grant is whole, and no
pages are offered to tick.

### Added
- **Admin › Access: an administrator for some Admin pages only.** In *Grant a role*, with Admin ticked, tick under
  *Admin pages* any of the fourteen: Health, Access, Directory quality, Email, Alerts and digests, Targets and
  assumptions, Privacy and retention, Reference data, Value names, Classifications and events, Reports shown,
  Scheduled extracts, Training records, Audit log. That person or group sees those pages in the navigation and no
  other Admin page, changes what is on them, and is refused the rest: the page, its forms and its files. None
  ticked, or all fourteen, is the whole role, as every Admin grant was.
  - Granting Admin again to someone who holds it replaces their pages, and the message says what the role now covers.
  - The grants list shows a limited Admin role with its pages in brackets; *Check someone's access* says what a
    person's Admin role covers.
  - Only a full administrator gives, limits or removes Admin, so someone limited to Access cannot make themselves,
    or anyone, an administrator. They can grant and remove the other roles. Nobody can limit their own Admin role.
  - Someone in several grants gets the pages of all of them; one whole Admin grant among them makes them a full
    administrator. Administrators named in `Insights:BootstrapAdmins` are always full.
  - Outside the dashboard's levels a limited administrator keeps their pages, as a full one keeps all of them. The
    data API's `health` call answers whoever may open Admin › Health. A change on a report page that only an
    administrator may make (a contract on Budget and renewal) stays with full administrators.
  - `dash.RoleGrant.Pages` holds the pages as their paths, comma-separated; NULL is the whole role.
- **Agents › Agent inventory: a *Created in* filter.** A box with the values the workbook's `CreatedIn` column holds
  (*Copilot Studio*, *Copilot Studio Lite*), *All* first. A choice keeps the list, its counts and its CSV to those
  agents. The period and the part of the organization still decide the use shown, and the choice stays on the page's
  own links: the period, the way down the organization, *All* and *Not used*, the sort and the search. It is read
  from `dbo.AgentInventory`, the sheet as the nightly workbook load keeps it; only a value the column holds reaches
  the query, as a parameter. The box appears when a workbook with the column is loaded.
- **Filters on a workbook list are one line each.** A page that lists the workbook's agents names its filters as
  `new("createdin", "Created in", "CreatedIn")`: the name in the address, the box's label, the sheet's column. No
  column is added to a table and the load does not change. Agent inventory has the one; Shared agents and the other
  lists have none.
- **`docs/BUILD-FROM-SOURCE.md`: compiling the dashboard yourself.** What a build needs (the .NET 10 SDK, the
  source, the NuGet packages), the 24 packages by name and version with what brings each in, building and installing
  with internet access, and building with none from a folder of the packages. A test fails when the list is not what
  a restore brings.

### Changed
- **The Admin role's description** on Admin › Access says it can be limited to pages.
- **A page that was refused names full administrators** as the people to ask, not one limited to some pages.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- **The pages of an Admin grant are set on Admin › Access only.** `Invoke-CopilotMaintenance.ps1 -Task GrantRole
  -Role Admin` grants the whole role.
- **The *Created in* filter was tested on the demo database** with a workbook shaped like a client's sample, and not
  against a client's own workbook.
- **Building with no internet access was tested on one PC**, with the package folder as the only source and an
  unreachable proxy standing in for no network, not on a server without a route out.

## [2.6.3] - 2026-10-08

An agent the audit log names two ways is one agent, with all its use and the workbook's name and owner; Admin › Access
removes every role of one person or group, or of several at once; the schema is held to backward compatibility from
this release on; and three new parts of the documentation: the naming conventions, what uses each `bi` table and
view, and every script in summary.

To upgrade from 2.6.2 (or 2.6.0, 2.6.1): with the nightly task disabled, replace the job server's scripts, run
`Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once, then install the dashboard package over the one in
place and enable the task again. The installer adds one column, `bi.DimAgent.MergedIntoKey`, and the procedure
`bi.usp_MergeAgents`, and runs it: the interactions kept under an agent's second identity move to the agent, once.
On a large database that first run rewrites those interactions in batches and can take some minutes; every run after
it reads one column and moves nothing. Agents the workbook proves are one are folded in by the next run of the agent
workbook load, the same night. Refresh the Power BI model in full once afterwards, as the installer says when it
moved anything. Nothing else is rebuilt.

### Fixed
- **One agent was counted as two where the audit log names it two ways.** A client's agent reports listed hundreds
  of agents the workbook "did not match", though the workbook held every one of them. Three cases, each now one
  agent with all its interactions under one key:
  - **An agent made in Microsoft 365 Copilot.** Records name it `Copilot.Studio.Default-<tenant>-<its id>` or
    `Copilot.Studio.Declarative.T_<its title id>`. Nothing in a record ties the two, but the agent workbook's row
    holds both ids. `tools\Import-AgentWorkbook.ps1` linked a workbook agent to one identity only, so the other was
    left without the workbook's name, owner and inventory details. It now marks every other identity the row matches
    exactly as another name for the agent. An agent keeps the key it had, so nothing that points at it moves.
  - **A SharePoint agent, and a declarative agent, written with and without its prefix**:
    `SharePointAgents.Declarative.SPO_<id>` and `SPO_<id>`, `Copilot.Studio.Declarative.T_<id>` and `T_<id>`. The
    agent is the one with the prefix. This needs no workbook.
  - **One of Microsoft's own agents under two variants**, such as
    `MicrosoftAgent.Word Drafting Agent.BuiltIn_WordDraftingAgent` and `...WordDraftingAgent`. The name in the id is
    Microsoft's own for the agent, so the same name is the same agent: the one seen first. This needs no workbook.
  Agents of your own that only share a name are never merged: two makers' *New Agent* have different ids and are two
  agents. The workbook's "matched" count does not change: it counts workbook agents the log knows, and they were
  linked already. What changes is the number of agents listed, the use shown for each, and the list of agents in use
  that the workbook does not cover, which is now only the agents it really does not list.

### Added
- **`bi.usp_MergeAgents`** (`Create-CopilotBiProcedure.sql`) and **`bi.DimAgent.MergedIntoKey`**. A row of
  `bi.DimAgent` whose `MergedIntoKey` is set is a second identity of the agent with that key. The procedure sets it
  for the prefix and Microsoft cases, follows a chain to its end, clears a mark that cannot stand, and moves what was
  kept under the second identity to the agent: the interactions (`bi.FactInteraction`), the flagged ones
  (`dash.FlaggedInteraction`), the workbook's links (`dash.AgentInventory`, `dash.AgentChildLink`), a name given by
  hand (`dash.AgentAlias`, where the agent has none), and `dash.AgentUse`. `bi.usp_RefreshBi` runs it at the end of
  every refresh and writes an interaction that arrives under a second identity with the agent's key from the start;
  the workbook load and the installer run it too. Nothing is deleted: the second identity's row stays, as the record
  of the name.
- **`bi.Agents` and `dash.Agent` list an agent once.** Both leave out the rows that are a second identity. A report
  that counts agents should count `bi.Agents`, not `bi.DimAgent`.
- **Admin › Access: remove every role of one person or group.** *Remove all*, at the end of a row's roles, removes
  every role that person or group holds, after asking.
- **Admin › Access: remove several people's roles at once.** A tick box on each row of the grants, *Select all on
  this page*, and *Remove every role from the selected* under the table. Up to 500 at once. Both removals are admin
  changes like any other: refused to anyone but an administrator, and recorded in the audit log with each person or
  group and the roles they held. An administrator who clears their own account is told so. Someone cleared keeps
  what their level and their AD groups give them.
- **The schema is held to backward compatibility.** From this release a release may add to the schema and may not
  take away from it: no table, view, procedure, column, parameter or grant to a role is dropped or renamed, a column
  keeps its type or widens it, a view keeps its columns in their places, and a new column or parameter never has to
  be given. `tests/schema-baseline.tsv` is the shape of the last release, both databases. CI compares what a build
  installs with it and with the baseline the last release's tag carries, then installs 2.6.2 and the last release
  from their tags, installs the build over each, and fails unless the databases end with the schema a new install
  has. `tools/dev/schema/Update-SchemaBaseline.ps1` takes the baseline again at each release, and refuses when the
  release breaks the one in place. This release changes the schema within the rule: one column that takes NULL, and
  one procedure.
- **`docs/SCRIPTS.md`: every script in summary.** What each script does, who runs it and when: setup and upgrade,
  the nightly run and the loaders it calls, the day-to-day tools, each SQL script in the order the installer runs
  them, the dashboard's, Power BI's, the development tools and the tests.
- **`docs/SCHEMA.md`: the naming conventions.** What a schema, a prefix, a suffix and a column's ending say about an
  object: who it is for, what kind it is, and what one row of it is.
- **`docs/SCHEMA.md`: what each `bi` table and view is for, and what uses it.** Every dimension and fact table with
  the view over it and its readers (the dashboard, its rollups, the Power BI model, reporting accounts), the
  housekeeping tables, and the views with no table of their own.
- **`tests/Test-SchemaCompatibility.ps1`** (in CI) and two sections of the SQL integration test: schema
  compatibility, and one agent with two identities, which runs the workbook load end to end through a stand-in for
  the Excel reader.
- **`tools\Import-AgentWorkbook.ps1 -ConnectionString`**, for the tests, which sign in to SQL Server with a login.

### Changed
- **The agent workbook load prefers the link an agent had.** When a second identity of an agent turns up that would
  match better, the agent keeps its key and the newcomer is folded into it.
- **`tools\Invoke-CopilotMaintenance.ps1 -Task NameAgent`** names the agent whichever of its identities is given.
- **CI checks out the whole history for the SQL integration job**, for the release tags it installs over.
- **The schema documents follow this release**: `docs/SCHEMA.md` (102 tables, 37 views, 1,324 columns, from 19
  scripts), `docs/REPORTING.md` and `docs/REPORTING-REFERENCE.md`, and both Word versions.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- **Checked on test data shaped like the client's, not on the client's.** The three cases were taken from query
  results a client sent (the ids, the workbook's columns, the counts) and reproduced in the tests. The first run on a
  real database, and the minutes it takes at 120 million interactions, were not measured.
- **The workbook case needs the workbook's row to hold both ids** (`SchemaName` with `EnvironmentId`, and `TitleId`).
  An agent the workbook does not list, or lists without a title id, stays as the log names it.
- **A merge is not undone.** If a workbook row was wrong, clear `MergedIntoKey` by hand; the interactions already
  moved stay with the agent until `bi` is rebuilt (`-Task RebuildBi`).
- **Microsoft's agents are merged on the name in their id alone.** Two different Microsoft agents given the same
  name segment would be counted as one.
- **Removing roles was checked on the demo company**: the page's markup, both requests and the audit log. The tick
  boxes and *Select all on this page* were not clicked in a browser by a test.
- **Compatibility is checked on the shape of the schema**: not on the meaning of a column whose name and type stay
  the same, nor on indexes and keys, nor on `audit.CopilotAudit` as the backfill's finalize script builds it.
- **The usage map of the `bi` schema was written from the code**, by which files read each table and view; it names
  the dashboard's report areas, not every page.
- The limits 2.6.2 listed for the two usage loaders, the name search and the mail log still stand.

## [2.6.2] - 2026-10-08

Every box that takes a person searches by the start of a first or a last name, from the third letter; Admin › Email
keeps the conversation with the mail server, to troubleshoot email that does not arrive; first plumbing to load the
usage and cost of GitHub Copilot and of Microsoft Foundry and Azure OpenAI; both certificates on Admin › Health; and
one name for a country the directory spells several ways.

To upgrade from 2.6.1 (or 2.6.0): with the nightly task disabled, replace the job server's scripts, run
`Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (it adds `audit.PipelineCertificate`, the eight tables
of `Create-CopilotExternalUsageSchema.sql` and the column `dash.NotificationLog.Detail`; nothing is rebuilt and no
data changes), then install the dashboard package over the one in place and enable the task again. The dashboard
works over a database not yet upgraded: it then keeps no mail conversations and shows the one certificate. The two
new loaders do nothing until they are set up: a nightly run whose settings name neither skips both, with a line each
in its log.

### Fixed
- **One country showed as several where the directory spells it several ways.** A client's Regions › Countries and
  offices had *USA*, *United States* and *United States of America (the)* as three countries, each with its own
  adoption. The directory load (`tools\Export-UsersWithHierarchy-ToSql.ps1`) now gives a country one name however
  Active Directory spells it: its two- or three-letter ISO code, its English name, that name with *(the)* after it
  or turned round as ISO's own list writes it (*Korea, Republic of*), with dots or in any case (*U.S.A.*, *usa*),
  and spellings in common use (*UK*, *Great Britain*, *Holland*, *Viet Nam*). The name is the English one a
  two-letter code already got (*United States*, *United Kingdom*). A value that names no country known is loaded as
  it is. Every report, the Power BI model and the `bi.Users` view read the loaded name, so all of them count the
  country once from the night after the upgrade; nothing is rebuilt and no table changes.

### Added
- **A person is found by three letters of a first or a last name.** Every box that takes a person now works one way:
  Compliance › Person record, the two managers of Leadership › Compare two teams, and on the Admin pages the person
  to grant or check in Access, an agent's owner, and a manager's digest. Nothing is searched until the third letter;
  then the names whose first name or last name begins with what was typed are offered, up to 20 (*mor* finds Avery
  Morgan and Morgan Petrov, not Seymour Hill; *avery mor* narrows it). A sign-in matches from its start too, and one
  typed in full is taken as it is. Who is offered is who the page may show: the viewer's part of the organization on
  a report, managers with a team at least the minimum group size on Compare, the whole directory on Admin pages. In
  privacy mode no report offers names. Each search is in the audit log (kind *Lookup*).
- **The mail server's conversation, on Admin › Email.** For every test message, and for every message that is not
  sent, the dashboard keeps what was said: the server, port and security it used and who signed in, each command it
  sent and each answer, and how it ended, with every cause of a failure. A new panel, *Troubleshooting: where the
  logs are*, shows the last test's conversation whole, names the other places to look (`dash.NotificationLog`, the
  web server's Windows Application log) and says what the common answers mean. *Recently sent* has a *Conversation*
  column with each kept conversation under **show**. What follows `AUTH` is masked and the message's own lines are
  left out: neither a password nor a digest's figures are kept. New column `dash.NotificationLog.Detail`.
- **GitHub Copilot usage and cost: `tools\Import-GitHubCopilotUsage.ps1`.** For a GitHub enterprise (Copilot
  Enterprise or Business), or one organization, from GitHub's REST API: every seat (`audit.GitHubCopilotSeat`), each
  day's usage metrics report (`audit.GitHubCopilotDay`, with the whole record as JSON), each person's day with the AI
  credits they used (`audit.GitHubCopilotUserDay`), and the billing usage lines for Copilot, this month and the last
  (`audit.GitHubCopilotCost`: quantity, price, gross, discount and net, in US dollars). The token is saved once on
  the job server (`-SaveToken`), encrypted for that computer, and is sent to GitHub's API only, never to a report
  file's address. `docs/GITHUB-COPILOT-USAGE.md` lists the values needed and has a part to hand to the enterprise
  owner: the policy to turn on, the token to create and its two scopes.
- **Foundry and Azure OpenAI usage and cost: `tools\Import-FoundryUsage.ps1`.** For the Azure subscriptions named:
  every model deployment of their Azure OpenAI and Foundry accounts (`audit.FoundryDeployment`), requests and input,
  output and total tokens per deployment, model and day from Azure Monitor (`audit.FoundryUsageDay`; the current
  metrics, or the older Azure OpenAI ones for an account that reports none), and the actual cost per account, meter
  and day from Cost Management (`audit.FoundryCostDay`). It signs in as the pipeline's own app with its certificate,
  or as an app of its own (`FoundryTenantId`, `FoundryClientId`, `FoundryCertificateThumbprint`), whose certificate
  Admin › Health then tracks with the others. `docs/FOUNDRY-USAGE.md` lists the values needed and has a part to hand
  to the Azure administrator: the two reader roles to assign.
- **Both loaders are optional steps of the nightly run.** Each is the run's last step when
  `copilot-audit.settings.psd1` names its source (`GitHubEnterprise` or `GitHubOrganization`; `FoundrySubscriptions`).
  **Where the settings do not, the run skips it and notes that in its log**, with the setting that turns it on.
  **A loader that fails does not fail the night**: its step row keeps the exit code, the log says the step is
  optional, and the run ends as it would have. Each part of a load is read on its own, so a part the token or the
  app may not read is left out and named, and the run ends *Partial*. A load can be run again over the same days:
  each table's rows are replaced in one transaction.
- **`audit.ExternalUsageRun`**, one row per run of either loader, and **Admin › Health › Other AI usage: GitHub
  Copilot and Foundry**: each source's last run, the days and rows, the newest day held and, for GitHub, when the
  token expires; amber for a partial load, a token within 14 days of expiry or no load for two days, red for a failed
  one with the service's own message. A source never loaded says it is optional and names its loader.
- **`Create-CopilotExternalUsageSchema.sql`** creates the eight tables; `Install-CopilotAudit.ps1` runs it, and the
  dashboard's account may read them.
- **`tests/Test-ExternalUsage.ps1`** (in CI), and a section of the SQL integration test that runs both loaders end
  to end against a stand-in for each service.
- **Both certificates on Admin › Health.** The pipeline signs in with two: one for the app that reads the audit log
  from Microsoft Purview, and one for the app that fetches the agent workbook from SharePoint Online. Health tracked
  only the first. *Certificates and audit searches* now has a card for each, green, amber inside the warning days
  or red once expired, and **Certificate details** sets the two side by side: what each is used for, subject,
  issuer, thumbprint, valid from, expiry, the app registration and tenant it signs in as, the store it is in, the
  job server, when it was last checked, and how to renew it. A certificate the settings name that the job server
  does not hold is shown as not found, in red.
- **The expiry alert watches each certificate on its own**: at *Warn about the app certificate* days (30), 14 and 3,
  and when it has expired, naming the certificate and what stops when it does; and once when the settings name one
  the job server does not hold. The audit app's keeps the state it had, so the upgrade sends no warning twice.
- **`audit.PipelineCertificate`**, one row for each certificate, rewritten by `Invoke-CopilotPipeline.ps1` at the start
  of every run (`Create-CopilotAuditSchema.sql`; `Install-CopilotAudit.ps1` adds it). A workbook fetched from a share
  or an address signs in as the task's account, with no certificate, and has no row. Until the job server and the
  database are upgraded, Health and the alert go on showing the one certificate each run recorded with itself.
- **`CountryNames` in `copilot-audit.settings.psd1`** (`-CountryNames` on the directory load): your own names,
  spelling = name, on top of the ones the script knows. A name given there wins, and reaches the script's own name
  for a country too: `'United States' = 'USA'` makes every spelling of it *USA*.
- **The directory load's log lists what it renamed**, with how many people each: *Countries given one name: USA ->
  United States (4,120); United States of America (the) -> United States (212)*.

### Changed
- **Leadership › Compare two teams no longer carries every manager's name in the page.** Its two boxes offered up
  to 2,000 managers from a list sent with the page; they now ask for the matches as you type, as every other box.
- **`Invoke-CopilotPipeline.ps1` has optional steps.** A step marked optional that fails is logged and recorded, and
  the run goes on. Only the two new loaders are optional; every other step stops the run as before.
- **The schema documents follow this release**: `docs/SCHEMA.md` (102 tables, 37 views, 1,323 columns, from 19
  scripts; a new section for the eight tables), `docs/REPORTING.md` and `docs/REPORTING-REFERENCE.md` (the new
  tables among the other layers, the two nightly steps, the scripts' text), and both Word versions.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- **Neither loader has called the real service.** Both run end to end in the tests against stand-ins that answer as
  GitHub and Microsoft document their APIs (seats over pages, report files, billing lines; accounts, deployments,
  metrics, cost, throttling, a refused token). The first real load of each should be checked against the service's
  own pages, as its guide says. Not verified at all: the hosts GitHub's report download links point to, and the
  fields inside a usage report beyond those the columns use.
- **No report reads the new tables yet**, and nothing in `bi` or `dash` does. A reporting tool can, with `SELECT` on
  them, which the `CopilotReporting` role does not hold: an administrator grants it table by table.
- **A GitHub login is not joined to a Microsoft 365 sign-in**, so GitHub's figures cannot be cut by department or
  manager. Foundry's usage has no person at all: Azure Monitor reports by account, deployment and model.
- **Foundry's cost is by account and meter, not by deployment**, and only accounts of kind *OpenAI* and *AIServices*
  are read.
- **Days in the new tables are UTC days**, as each service reports them, not the reporting time zone's.
- **The GitHub token is encrypted for the job server, not for one account** (Windows data protection, machine
  scope): restrict who can read its file, as the guide says.
- **The name search was checked through its address and the page's markup, on the demo company**; the script that
  asks as you type was read, and the layout audit loaded every page with it, but no keystrokes were typed in a
  browser by a test.
- **The mail conversation was checked against a stand-in relay** on this machine, with a sign-in accepted and one
  refused, without TLS. A real relay's STARTTLS exchange is logged by the same library and was not exercised.
- The Word documents and the guides' SQL carry the limits 2.6.1 listed.

## [2.6.1] - 2026-10-07

The two reporting guides as Word documents, and both guides brought up to this release. Nothing in the scripts, the
databases or the dashboard changes.

To upgrade from 2.6.0: nothing to run. The job server's scripts, the SQL scripts and the dashboard package are those
of 2.6.0. The Word documents are attached to the release, and are in the source zip's `docs` folder.

### Added
- **`docs/REPORTING.docx` and `docs/REPORTING-REFERENCE.docx`**: the brief guide (9 pages) and the reference (about 250)
  as Word documents, to hand to a reporting team that does not read the repository. US Letter; the headings are
  Word's own, so the Navigation pane lists them; a table's heading row repeats on each page; the scripts are set in
  a monospace block. Both are attached to the release as files of their own.
- **`tools/dev/schema/build_docx.py`** writes them from the Markdown (it needs `python-docx`), and the release
  checklist says to run it whenever a guide changes.

### Changed
- **Both guides are written for this release.** The reference's column tables and script text already followed 2.6.0
  (the two columns of `audit.CopilotLoad`, the load procedure); its guide now says what those columns hold, and both
  say where the Word versions are. Every `sql` block of both was run again, against a demo database of this release
  as a member of `CopilotReporting`: 63 blocks, none with an error.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- **The Word documents were checked by opening them in Word and reading them back, not page by page**: their
  headings, tables, lists and code blocks are all there and no Markdown is left in the text. A link is its text,
  not a link.
- **Nothing in CI reads a Word file**, so the two can fall behind the Markdown if the checklist step is missed. The
  Markdown guides are the ones the build keeps true to the scripts.
- The guides' SQL was not run inside Grafana, as in 2.5.9.
- **Not run for this release, as nothing they check changed:** the layout audit of the dashboard's pages, and the
  Power BI model.

## [2.6.0] - 2026-10-07

Two new Leadership reports, one to set two managers' teams side by side and one that gathers what the other reports
say to do; clearer names for figures and columns; two reports folded into the page beside them; and Admin › Health's
*Audit searches* card says what the last load took, where it read *0 submitted* after every good night.

To upgrade from 2.5.9 (or 2.5.8): with the nightly task disabled, replace the job server's scripts, run
`Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once (it adds two columns to `audit.CopilotLoad` in both
databases; nothing is rebuilt and no data changes), then install the dashboard package over the one in place. The
dashboard works over a database not yet upgraded, and shows the last load without its count of searches until it is.

### Added
- **Leadership › Compare two teams.** Two managers' teams side by side, each manager with everyone under them, over
  the same period: people, Premium license holders, adoption, the share using Copilot and active in the last 7 days,
  interactions and days active per active person, prompts per session and sessions with a follow-up, each with the
  difference between the two in words (*57 more*, *9.3 points lower*); both teams' share of people using Copilot and
  interactions per person over time; and each app's share of each team's use. The side-by-side table downloads as a CSV, as does the list on What to act on. The managers are chosen by name from
  a list of those in the viewer's part of the organization, or by sign-in. The rules that decide whose part of the
  organization a viewer may open decide it here: a manager outside the viewer's part, a team with fewer enabled
  people than the minimum group size, and any team in privacy mode are not shown. No table or column is added for it.
- **Leadership › What to act on.** What the other reports say to do, as one list of counts for the viewer's part of
  the organization: license holders with no licensed use in the last 30 days, license holders to train, regular
  users of the free Copilot Chat ready for a license, Copilot licenses on non-human accounts, parts of the
  organization more than 10 points under the adoption around them (the lowest three named), adoption targets
  behind or missed, and, for holders of the Security role, jailbreak attempts and prompt injections. Each finding
  says why it matters and links to the report with the detail; a report the viewer cannot open is named with the
  role it needs. A finding with nothing to report is left out. No one is named.

### Changed
- **Two reports joined the page beside them**, so each subject is on one page. Nothing they showed is lost, and an
  old address or bookmark to either is answered *Page not found*, with the reports nearest to it.
  - *Security › Security signals by unit* is the last panel of **Security › Security signals**: the rate per 1,000
    interactions for each unit at each point, under the period's rate by unit that page already had.
  - *Governance › Copilot controls* is part of **Governance › Models and controls** (was *Models and web
    search*), which already had its three headline figures: memory updates over time, deferred data-loss checks
    over time, and web search by unit are panels there.
- **Clearer figure names.** 41 headline figures that were one word or a fragment say what they count: *Top* is
  *Highest adoption*, *Open* is *Open flags*, *Cost* is *License cost*, *Assigned* is *Licenses assigned* or *Seats
  assigned*, *Individual contributors'* is *Individual contributors' adoption*, and so on. The same thing has one
  name: *Grounded on the web* is *Searched the web* everywhere, and *Unused for 30+ days* is *Unused for 30 days or
  more*.
- **The page links under a long list mark the pages left out with a dot, not an ellipsis**, which the dashboard keeps
  for nothing: a label is shown whole.
- **Column headings say their window the same way.** *Days used (30)*, *Interactions (30)*, *Days used (of 30)* and
  *Days of use, last 30* all read *..., last 30 days*, on Upgrade, train or revoke, Rollout waves, License
  optimization, Fading use and the lists beside them; a CSV downloaded from those lists has the new headings.
  *Signals* is *Security signals*, and three one-word headings name their column (*Called by*, *Server*, *Dataset*).

### Fixed
- **Admin › Health said *0 submitted to Microsoft Purview in the last 24 hours* after every night that succeeded.**
  The *Audit searches* card counted the rows of a load's search windows, and the merge empties those when the load
  is done: the card could only show a load that was still running or had stopped, and read as if nothing had been
  fetched. It now says what is waiting, then what the last load took: when it was merged, the records it fetched
  and how many were new, and in how many searches. `audit.usp_MergeCopilotLoad` keeps that count with the load, in
  two new columns of `audit.CopilotLoad` (`Searches`, and `SearchesResubmitted` for those Microsoft Purview had to be
  asked for more than once); a load merged before shows its records without them, and a dashboard over a database
  not yet upgraded does the same.

### Removed
- **Security › Security signals by unit** and **Governance › Copilot controls**, each now part of the page beside it
  (see Changed). Their addresses answer *Page not found*, with the reports nearest to them. A setting that turned
  either off in Admin › Reports shown is left in place and does nothing.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- **The least-used reports are not removed.** These seven stay, and are the ones to turn off in Admin › Reports
  shown where they are not wanted: Enablement › Conversation depth, Regions › Working patterns, Adoption › Drops and
  spikes, Forecasting › License action outcomes, Compliance › Labeled content by unit, Adoption › Retention by
  license month, Agents › Agent hand-offs. The list is a judgment from what each shows, not from how often it is
  opened: the audit log of page views (`dash.AuditLog`) gives the real ranking on an install.
- **Compare two teams compares managers' teams, not departments.** A team is a manager and everyone under them, from
  the org chart.
- **Not tested:** page speed of the two new reports at 40 and 120 million interactions (they read the daily rollups
  and, for the app mix, the interactions of the two teams for the period), and the Power BI model in Power BI
  Desktop, which this release does not change.
## [2.5.9] - 2026-10-07

Two guides for a team that builds its own reports on the databases, in Grafana or any other tool that reads SQL
Server: a brief one, and a reference with every table and view and the text of the scripts that create them.
Nothing in the scripts, the databases or the dashboard changes.

To upgrade from 2.5.8: nothing to run. The job server's scripts, the SQL scripts and the dashboard package are
those of 2.5.8, so an install of 2.5.8 can stay as it is. The guides are in the source zip's `docs` folder, and in
the repository.

### Added
- **[docs/REPORTING.md](docs/REPORTING.md): reporting on the Copilot data, the brief guide**, about ten pages. What
  the two databases and their three schemas hold; how and when the data arrives, and what that means for a report
  (once a night, the last two days not final, a full rebuild, the ways history is restated); the 26 `bi` views
  that are the reporting interface and how they join; the reporting role and how to get a Windows account or a
  SQL login into it; ten rules every query follows; the figures as the dashboard and the Power BI model define
  them; Grafana's data source and dashboard settings, the two conversions between Grafana's UTC range and the
  data's local days, variables and annotations; nine queries to start from; privacy mode, small groups, and that
  nothing in SQL limits which people a reporting account reads.
- **[docs/REPORTING-REFERENCE.md](docs/REPORTING-REFERENCE.md): the reference**, in three parts.
  - *Part A, the guide*: the system in one page; how `Install-CopilotAudit.ps1` creates the schema, script by
    script; which procedure fills which table each night, how much a night rewrites and what a report must expect;
    access, with what a member of `CopilotReporting` can and cannot read and the grants an administrator may add
    by hand; every reporting view column by column, with what each column means; each figure as SQL; some forty
    Grafana queries (usage, breakdowns, adoption and licenses, sessions, agents, security and content, a viewer's
    own people only, freshness); the other layers and when a report needs them; and how to check a report against
    the dashboard.
  - *Part B*: every table and view, column by column, the text of `docs/SCHEMA.md`.
  - *Part C*: the full text of the installer, the 18 SQL scripts, the nightly pipeline, the agent workbook import
    and the dashboard's installer, in the order a new install runs them.
- **`tools/dev/schema/Build-ReportingReference.ps1`** writes Parts B and C from `docs/SCHEMA.md` and the scripts,
  and **`tests/Test-ReportingReference.ps1`**, in CI and the release, fails when the reference is behind them, when
  a view the scripts create in `bi` is not described in the reference and named in the brief guide, when either
  names something in `bi` that no script creates, or when the brief guide passes 20 pages.

### Changed
- **docs/SCHEMA.md counts what it describes**: 93 tables (and the 2 left over from 1.x), 37 views and 1,208 columns.
  It said 90 and 1,162, the counts from before the agent workbook's three tables and the columns added since.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- **The guides' SQL was not run inside Grafana.** Every `sql` block of both ran against the demo database as a member
  of `CopilotReporting`, with Grafana's macros (`$__timeFrom()`, `$__timeTo()`) and the `tz` variable replaced by
  fixed values: 63 blocks, none with an error (the one over `bi.AgentEvents` returns no rows there, as the demo has no Copilot Studio records). The data source settings, the macros and `${__user.login}` are as
  Grafana documents them; check them against the Grafana version in use.
- **A reporting account cannot read the reporting time zone, the refresh log or whether a rebuild is under way.**
  The role reads the `bi` views only. The guides say to ask the administrator for the zone, and give two grants an
  administrator may add by hand (`bi.RefreshRun`, `bi.RebuildInProgress`); the installer does not make them.
- **Not run for this release, as nothing they check changed:** the layout audit of the dashboard's pages, and the
  Power BI model against the demo database.

## [2.5.8] - 2026-10-06

The agent workbook set beside the audit log and the directory: agents whose owner has gone, agents whose settings
disagree with their use, and autonomous agents no longer counted as unused. Every Owner column shows names, every
long list pages the same way, and three reports are simpler.

To upgrade from 2.5.7: replace the job server's scripts, run `Install-CopilotAudit.ps1 -Dashboard` once (it adds five
columns to `dash.AgentInventory`; nothing is rebuilt), install the dashboard package over 2.5.7, then run
`.\tools\Import-AgentWorkbook.ps1` once, or wait for the night, to fill them. Until `Install-CopilotAudit.ps1` has run,
the import stops and says so.

### Added
- **Agents › Agents without an owner.** The workbook's agents whose owner (`OwnerIdUPN`) is not in the directory loaded
  from Active Directory (most likely they left), has a disabled account, or is not set, the most used first, with the
  owner's manager (who to ask for a new owner) and department. Below, every agent by its owner's department: agents,
  those used in the period, their interactions and those without an active owner.
- **Agents › Agent checks**: where an agent's settings in the workbook and its use in the audit log disagree, each a
  *breach* to act on or a *review*:
  - quarantined (`IsQuarantined`), but used in the period (breach);
  - web search off (`IsWebSearchEnabled`), but its interactions searched the web (breach);
  - no authentication (`Authentication`), but used (review);
  - its owner left the directory or is disabled, but it is still used (review);
  - in a developer, trial or sandbox environment (`EnvironmentSku`) and used by 25 people or more: move it to production (review);
  - on the AgentsInProd sheet, but not used in the period and not autonomous (review).
  Each check's count is a figure at the top, and the list can show one check at a time.
- **Autonomous agents.** An agent with triggers or flows (`Triggers`, `Flows`) can work with nobody chatting to it, so
  with no interaction in the period it is *Autonomous (no chat)*, not *Not used*: on Agent inventory, Shared agents,
  Agents in production and Agent detail, in the *Not used* figures and the *Not used in the period* filter, and in
  Agents in use's *Listed agents not used*. Agent inventory counts them in a figure of their own.
- **A department filter on Adoption › Departments and Enablement › Champions**, every department by default.

### Changed
- **Every Owner column shows the owner's name**: Agents in use, Agent inventory, Shared agents, Agents in production,
  Build and publish, Agents costing credits, Agents without an owner, Agent checks and Security's triage. The name
  comes from the directory loaded from AD (owners who never used Copilot included), else the report tables; a
  sign-in neither knows is shown as it is. Admin › Reference data still takes a sign-in.
- **One way of paging, on every report.** A list paged on the server had *1–50 of N, Previous, Next* above it, beside the
  search box; a long table paged in the browser (2.5.7) had numbered pages under it. Both now have the same links
  under the list, in the same look: the count, Previous, the first and last pages and those around this one, and
  Next, 50 rows to a page. The search box and the sort stay above a server's list.
- **Licensing › License pool has no filter bar**: its seats are the tenant's as they stand, which no period or part of
  the organization changes.
- **Adoption › Leaderboard no longer ranks by company**: by department, division, country or office.

## [2.5.7] - 2026-10-06

The workbook's agents are matched to the audit log's by the identities the audit log really gives them, so far
more of them are found; the agent pages' counts agree; agents of one name are told apart by their environment.
The offline zip carries ImportExcel, Agents in production names owners, and every long table is shown 50 rows
at a time.

To upgrade from 2.5.6: replace the job server's scripts from the offline zip (it brings `Modules\ImportExcel`),
run `Install-CopilotAudit.ps1 -Dashboard` once (it adds four columns to `dash.AgentChildLink`; nothing is
rebuilt), and install the dashboard package over 2.5.6. A copy of ImportExcel saved into `Modules` by hand can stay
or go; the zip's is the same version. Then run `.\tools\Import-AgentWorkbook.ps1` once, or wait for the night: it
matches every agent again, and prints how. Until `Install-CopilotAudit.ps1` has run, the import stops and says so.

### Fixed
- **Most of the workbook's agents were not matched to their use.** 2.5.6 matched on the schema name an audit
  identity ends in, cut at its last hyphen, and on GUIDs inside it. The audit log names a Copilot Studio agent
  `Copilot.Studio.<EnvironmentId>-<SchemaName>` (the default environment's id is `Default-<tenant id>`) and an Agent
  Builder or Copilot Studio lite agent `Copilot.Studio.Declarative.<TitleId>`, so a schema name with a hyphen in it
  and every declarative agent were missed. An agent is now matched, in order: on its environment and schema name;
  on its title id (with the `T_` added where the workbook leaves it off); on the schema name Copilot Studio's own
  authoring records give its bot id (`audit.AgentEvent`), with its environment; then, loosely, on the schema name
  alone, the bot id or the Entra agent id. A loose match is taken only where one workbook agent claims the audit
  log's agent: a schema name used in two environments matches neither, and is counted. Each load prints how many
  agents each rule matched, and how many were left.
- **Agent inventory and Agents in use counted unused agents differently.** Agents in use counted the audit log's
  agents that one workbook agent was shown against; Agent inventory counted the workbook's agents. Both now count
  the workbook's: *Not used in the period* on one equals *Listed agents not used* on the other, and *Agents used*
  says how many of them the workbook lists and how many it does not (deleted, unmatched, or Microsoft's own).
- **Child agent usage merged different children of one name.** It grouped children by name, and Copilot Studio calls
  every new child agent "Agent", so the children of four parents in four environments were one "Agent" with four
  parents. A child is now what the ParentChildAgent sheet says it is: a *child agent* (RelationshipType without
  "Connected") lives inside its one parent and is known by its component id; a *connected agent* is an agent of its
  own, which several parents can call, known by its row in the inventory (its environment and the schema name
  `SchemaName` ends in) or by that pair. Children that share a name are told apart: a child agent by its parent
  (*Agent (in IT Helpdesk)*), a connected agent by its environment (*Brief Word Renderer (Sales Dev)*). Parents use
  the inventory's names, so two parents of one name are told apart by their environment too, and so is a parent the
  inventory does not list (*Advisor (Developer · 015d2539)*: the sheet's EnvironmentSku and the start of its
  EnvironmentId, where the inventory has no name for the environment). The report has a
  *Kind* column and the parent's environment, and a connected agent links to its own detail. `dash.AgentChildLink`
  gains `ChildKey`, `ChildKind`, `ChildInventoryAgentId` and `ParentEnvironment`.

### Changed
- **The start page is a page of areas, not of every report.** Each area (Leadership, Adoption, Licensing and the
  rest) is one large card in a grid: its name, who it is for and how many reports it holds. Selecting a card opens
  its reports in a window, under their headings and each with what it answers, as *About these reports* does; Escape,
  its × or a click outside closes it. A card's *Start with* opens the area's first report in one click. Your most
  used reports are a row of up to six shortcuts above the cards, and the sidebar's *Your most used* stays folded on
  the start page. The access notice is one line, its detail behind *More*. Without script, a card opens the area's
  first report.
- **Agents of one name show their environment**: two workbook agents called *HR Assistant* are *HR Assistant (HR
  Prod)* and *HR Assistant (Sales Dev)*, on every page and in Power BI; with the environment the same too, the schema
  name follows it. An agent whose name is its own is shown as it is. The workbook's own name stays in
  `dbo.AgentInventory`.
- **Agents in production shows each owner by name**: the directory's display name for the workbook's `OwnerIdUPN`,
  or the UPN where the directory does not have the person.
- **Every report's long tables show 50 rows at a time.** A table the server sends whole, of more than 50 rows,
  now shows a page in the browser, with the row count, the pages around this one and Previous and Next under it.
  Sorting by a column orders every row and starts again from the first page; a total row stays on each page; a
  print and the CSV download hold every row. Lists the server pages (Agent inventory, an agent's users, the audit
  log and the rest) were 50 to a page already.

### Added
- **ImportExcel in the offline zip** (`copilot-audit-backfill-v2.5.7-offline-win-x64.zip`, `Modules\ImportExcel\7.8.10`),
  so `tools\Import-AgentWorkbook.ps1` runs on a server with no gallery access. ImportExcel and the EPPlus library
  in it are not signed, so `tools\Save-CopilotAuditModules.ps1` pins the version with a SHA-256 of every file in it
  and refuses a download that differs; the Graph module's signature check is as before. The bundle's
  `NOTICE-BUNDLED-MODULES.txt` names both, with their licenses (Apache 2.0; EPPlus, LGPL). PnP.PowerShell, for
  SharePoint Online, is still saved by hand.

## [2.5.6] - 2026-10-06

The agent workbook becomes the list of agents. It is fetched each night from SharePoint Online (the newest
workbook in a library, as an app of its own) or from a share; the reports name and own agents from it, show
which are shared and which are in production, flag the agents no one used, and follow connected agents from
parent to child. Admin › Health says when it last reached the tables, and each nightly run writes a log of
its own.

To upgrade from 2.5.5 (or 2.5.4):

1. Replace the job server's scripts, keeping `copilot-audit.settings.psd1` and `logs`.
2. Run `Install-CopilotAudit.ps1 -Dashboard` once. It adds `dash.AgentInventory`, `dash.AgentChildLink` and
   `dash.AgentInventoryRun`, and replaces the `dash.Agent` view and `bi.usp_NameAgents`. Nothing is rebuilt.
3. Install the dashboard package over 2.5.5.
4. For the workbook from SharePoint Online:
   - Register an app for it (or use an existing one) with a certificate, and give it SharePoint's
     **Sites.Selected** application permission, admin-consented; a SharePoint administrator then grants it
     read on the site: `Grant-PnPAzureADAppSitePermission -AppId <its client id> -DisplayName 'Copilot agent
     workbook' -Site <site address> -Permissions Read`. (Or Sites.Read.All, for every site.) The certificate
     goes in the job server's LocalMachine\My, readable by the task's account.
   - Put PnP.PowerShell beside the scripts with ImportExcel: `Save-Module ImportExcel, PnP.PowerShell -Path
     D:\CopilotAudit\Modules`. PnP.PowerShell needs PowerShell 7.4.6 or later.
   - Add to the settings file:
     ```powershell
     AgentWorkbookSiteUrl               = 'https://contoso.sharepoint.com/sites/AI'
     AgentWorkbookFolder                = 'Shared Documents'      # the Documents library, or a folder in it
     AgentWorkbookFilter                = '*.xlsx'
     AgentWorkbookClientId              = '<the app''s client id>'
     AgentWorkbookCertificateThumbprint = '<its certificate''s thumbprint>'
     AgentWorkbookTenantId              = 'contoso.onmicrosoft.com'   # only when not the TenantId above
     ```
   - Run `.\tools\Import-AgentWorkbook.ps1` once, as the task's account: with no parameters it reads the
     settings file, as the nightly run does.
   From a share instead, `AgentWorkbookUrl = '\\fileserver\Copilot\Agents.xlsx'` is enough.

### Added
- **The newest workbook from SharePoint Online.** `tools\Import-AgentWorkbook.ps1` signs in with PnP.PowerShell
  as its own app registration and certificate, kept in the settings file apart from the pipeline's app
  (`AgentWorkbookClientId`, `AgentWorkbookCertificateThumbprint`, and `AgentWorkbookTenantId` when the site is in
  another tenant), and takes the most recently created file matching `AgentWorkbookFilter` in
  `AgentWorkbookFolder`. Run with no parameters it reads everything from the settings file.
- **Shared agents** (Agents): the workbook's agents with at least one viewer (`ViewerUsers` or `ViewerGroups`
  not 0), their viewers and editors, and their use in the period; unused ones flagged.
- **Agents in production** (Agents): the agents on the AgentsInProd sheet, their channels and their use in the
  period from the audit log; unused ones flagged.
- **Child agent usage** (Agents): each child agent on the ParentChildAgent sheet, how many parent agents call it
  and which, each parent's people and interactions in the period, and the child's totals across its parents
  (interactions added up, people counted once); a choice of one child.
- **Admin › Health › Agent inventory (Excel)**: when the workbook last reached the tables, how many agents and
  how many the audit log knows, the file and when it was created, marked fresh, stale or old like the other
  steps; a later load that failed is named with its reason. Each load is kept in `dash.AgentInventoryRun`.
- **`dash.AgentInventory` and `dash.AgentChildLink`**, the tables the agent reports read, filled from the sheets
  on each load. The sheets themselves are still loaded as they come into `dbo` (AgentInventory, AgentsInProd,
  ParentChildAgent), emptied and loaded again each night.

### Changed
- **Agent names and owners come from the workbook.** The name is the workbook's `AgentName`; where it is
  empty, or the workbook does not list the agent (one since deleted), a name set in Admin › Reference data, else
  the audit log's. The owner is the workbook's `OwnerIdUPN`. This holds on every page that names an agent, and in
  the report tables Power BI reads (`bi.usp_NameAgents`, run after each load). 2.5.5 wrote the names into Admin's
  own table (`dash.AgentAlias`, marked *Agent workbook*); the first 2.5.6 load removes those rows.
- **Agent inventory** lists the workbook's agents, all of them (paged, searchable, sortable): owner, environment,
  shared, in production, created, last published, last used, people and interactions in the period, and
  whether anyone used it, with a filter for those no one did. Without a workbook it is as before.
- **Agents in use** says whether each agent is shared and whether the workbook lists it: a Copilot Studio agent
  it does not list was deleted, or is not in it yet. A figure counts the listed agents no one used.
- **Agent detail** shows every column of the agent's row on the workbook's first sheet, whatever columns the
  workbook has (GUIDs included), and opens a listed agent no one has used, flagged as such.
- **A log for each nightly run.** `logs\nightly-<date>-<time>.log` (and `history-…`), where a second run on one day
  appended to the first's log.
- **The matching runs on equal keys**: the schema name, the first GUID and the title id an audit identity carries,
  against the workbook's `SchemaName`, `AgentId`, `TitleId` and `EntraAgentId`, so 13,000 agents match in
  seconds. `OwnerIdUPN` is read as the sample workbooks name it (2.5.5 read `OwnerUPN`).

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- The workbook lists Copilot Studio agents; Microsoft's own agents (Researcher, Analyst) keep the audit log's names.
- A new agent first used tonight is matched to the workbook the next night, after tonight's load has seen it.

## [2.5.5] - 2026-10-05

Agents under the names your inventory gives them. An Excel workbook of agents, kept outside the
audit log, is loaded into the Copilot database each night, and the dashboard names each agent from
it: a Copilot Studio agent the audit log knows only by `cre12_hrPolicyBot` shows as
*HR Policy Advisor*.

To upgrade: replace the job server's scripts. Nothing in SQL or the dashboard changed, and nothing
is rebuilt. The workbook is optional: without `AgentWorkbookUrl` in the settings the nightly run is
as before. To use it:

1. Put the ImportExcel module beside the scripts, so the nightly task's account finds it: on a
   machine that reaches the PowerShell Gallery, `Save-Module ImportExcel -Path D:\CopilotAudit\Modules`.
2. Add `AgentWorkbookUrl = 'https://intranet/agents.xlsx'` (an http(s) address the task's account
   can read, or a file or UNC path) to `copilot-audit.settings.psd1`.
3. Run `.\tools\Import-AgentWorkbook.ps1 -Url <the address> -SqlServer SQLPROD01` once by hand, as
   the task's account, and read its lines: each sheet's rows, then how many agents it named.

### Added
- **`tools\Import-AgentWorkbook.ps1`.** Downloads the workbook and loads its sheets, each into its
  own table in the Copilot database: by default `AgentInventory`, `AgentsInProd` and
  `ParentChildAgent` into the `dbo` tables of those names (`-Sheets` maps others). A sheet's first
  row names its columns. A table that does not exist is made, one text column for each heading,
  and a heading added later becomes a column. Each table is emptied and loaded again in one
  transaction, so a reader never sees it empty; a sheet that is empty or missing leaves its table
  as it was, so a bad download empties nothing.
- **Agent names from the inventory.** The script then names the dashboard's agents
  (`dash.AgentAlias`) from `AgentInventory`'s `AgentName`, with `OwnerUPN` as the owner. An agent
  is matched on the identity the audit log gives it: the schema name it ends in (`SchemaName`)
  first, then the bot id (`AgentId`), the title id (`TitleId`, such as `T_…`) or the Entra agent
  id (`EntraAgentId`) it holds. `BlueprintId` is not used: agents share one. A name an
  administrator set in Admin › Reference data is never changed; a name the workbook gave is
  updated when the workbook renames the agent, and removed when the workbook drops it. The
  dashboard shows the names at once. Power BI's agent names still come from the audit log.
- **A nightly step, *Agent workbook from Excel***, after the licenses, when the settings name
  `AgentWorkbookUrl`. It fails the night like any other step, so a workbook that cannot be read
  shows on Admin › Health.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- The download signs in as the task's Windows account, which suits an intranet site, SharePoint
  Server or a file share. A SharePoint Online or OneDrive link needs a sign-in the script does not
  make: copy the workbook to a share the account can read, and point `AgentWorkbookUrl` at it.
- `AgentInventory` must carry the columns `AgentId`, `AgentName`, `SchemaName`, `TitleId`,
  `EntraAgentId` and `OwnerUPN` for the naming; without one of them the sheets still load and the
  naming step fails.

## [2.5.4] - 2026-10-04

A night's refresh no longer grows with the license history, and two tools show where a night's time
goes. The session build and the report-table (`bi`) refresh each worked out every license change
from the records every night, and the session build looked each session up in them without an
index: with a license history of millions of events, both took long whatever the night's load. The
changes are now kept in a table as the license events are shredded, and sought.

One night's refresh in the lab, over 120 million interactions and a license history of 4,000,000
events, before and after; both wrote the same rows:

| Stage of the night | 2.5.3 | 2.5.4 |
|---|---|---|
| Sessions (60,852, from 329,445 records) | 22 min 36 s | 45 s |
| Report tables (220,480 interactions, 304,308 license changes) | 17 min 7 s | 2 min 24 s |
| Dashboard totals | 2 min 35 s | 2 min 9 s |
| The three together | 42 min 24 s | 5 min 24 s |

To upgrade: both databases and the job server's scripts change, so run `Install-CopilotAudit.ps1`
from this release with the nightly task disabled. It works out the kept changes once (about two
minutes for 4,000,000 license events in the lab). It also shreds every license record one last
time, to record that the shred finished, unless `-LicenseEventsShredded` says that it did (step 8);
later runs shred only what is new. The dashboard is 2.5.3's: a site on 2.5.3 can stay as it is, and
one on 2.5.2 or 2.5.1 installs this release's package for 2.5.3's daily charts. No figure on any
report changes. The steps, from 2.5.2, with a job server in `D:\CopilotAudit`, a site in
`C:\inetpub\CopilotInsights`, SQL Server `SQLPROD01` and the two databases under their usual names;
add `-TrustServerCertificate` (and `-C` to sqlcmd) where the settings file has it.

### To upgrade from 2.5.2, step by step

On the job server, in an elevated PowerShell 7 window, as an account that owns both databases, in
the folder holding the downloaded files:

| # | Command | What it does |
|---|---|---|
| 1 | `Disable-ScheduledTask -TaskName 'Copilot audit - nightly'` | Keeps the nightly run from starting during the upgrade. If `State` shows `Running`, or Admin › Health shows a run under way, let it finish first: the installer refuses to run beside it. |
| 2 | `sqlcmd -S SQLPROD01 -E -Q "BACKUP DATABASE [CopilotAudit] TO DISK = N'CopilotAudit-pre-2.5.4.bak' WITH COPY_ONLY, COMPRESSION, CHECKSUM"` | Backs up the Copilot database to SQL Server's default backup folder. `COPY_ONLY` leaves the regular backup chain alone. |
| 3 | `sqlcmd -S SQLPROD01 -E -Q "BACKUP DATABASE [CopilotLicenseEvents] TO DISK = N'CopilotLicenseEvents-pre-2.5.4.bak' WITH COPY_ONLY, COMPRESSION, CHECKSUM"` | Backs up the license-event database the same way. This release changes it. |
| 4 | `(Get-FileHash .\copilot-audit-backfill-v2.5.4-offline-win-x64.zip -Algorithm SHA256).Hash -eq (Get-Content .\copilot-audit-backfill-v2.5.4-offline-win-x64.zip.sha256 -Raw).Split(' ')[0]` | Prints `True` when the download matches its published hash. |
| 5 | `Unblock-File .\copilot-audit-backfill-v2.5.4-offline-win-x64.zip` | Removes the downloaded-from-the-internet mark, so the scripts are allowed to run. |
| 6 | `Expand-Archive .\copilot-audit-backfill-v2.5.4-offline-win-x64.zip -DestinationPath D:\ -Force` | Unpacks the release to `D:\copilot-audit-backfill-v2.5.4-offline-win-x64`. |
| 7 | `robocopy D:\copilot-audit-backfill-v2.5.4-offline-win-x64 D:\CopilotAudit /E /XF copilot-audit.settings.psd1 /XD logs` | Replaces the scripts with this release's. The settings file and the logs are left as they are. An exit code under 8 is success. |
| 8 | `Set-Location D:\CopilotAudit; .\Install-CopilotAudit.ps1 -SqlServer SQLPROD01 -Database CopilotAudit -LicenseDatabase CopilotLicenseEvents -Dashboard -LicenseEventsShredded` | Upgrades both databases. In the license-event database it adds an index and the table of kept SKU changes, and works them out once from the events already shredded: it says *Working out the SKU changes of the license events already here, once (2.5.4)*, then how many it kept and how long it took. **`-LicenseEventsShredded`** says that the last run of `Install-CopilotAudit.ps1` on this database ended with `Done.`, so every license record is shredded and whole: the installer records that, says *every one of … record(s) is shredded already, so none is read again*, and reads no license record. **Leave the switch out** if that run was stopped or failed part way, or if nobody can say: the installer then shreds every license record once more (it says *once more, to record that every one is shredded*, and takes as long as that step took in earlier upgrades), which mends any event a stopped shred left without its properties. Either way no later run reads them all again. In the Copilot database it replaces the session and report-table procedures, and rebuilds the dashboard's org chart and today's rollups. It ends with `Done.` With `SessionLicenseDatabases` in the settings, add `-LicenseEventDatabases` with the same list. |
| 9 | `sqlcmd -S SQLPROD01 -d CopilotLicenseEvents -E -Q "SELECT RunId, StartedUtc, EndedUtc, Events, Changes FROM audit.LicenseSkuChangeRun ORDER BY RunId; SELECT COUNT(*) AS Kept FROM audit.LicenseSkuChange; SELECT Name, Value FROM audit.PipelineSetting WHERE Name LIKE N'LicenseShred%';"` | Shows what step 8 did: one run (two when it shredded once more) with `Events` every license event, `Changes` and `Kept` the SKU changes kept for them, and one mark, `LicenseShredCompleteUtc`. A mark named `LicenseShredInProgress` means a shred did not finish: run step 8 again. |

On the web server, in an elevated Windows PowerShell 5.1 window, in the folder holding
`copilot-audit-backfill-v2.5.4.zip`, `copilot-insights-v2.5.4.zip` and their `.sha256` files:

| # | Command | What it does |
|---|---|---|
| 10 | `(Get-FileHash .\copilot-audit-backfill-v2.5.4.zip -Algorithm SHA256).Hash -eq (Get-Content .\copilot-audit-backfill-v2.5.4.zip.sha256 -Raw).Split(' ')[0]; (Get-FileHash .\copilot-insights-v2.5.4.zip -Algorithm SHA256).Hash -eq (Get-Content .\copilot-insights-v2.5.4.zip.sha256 -Raw).Split(' ')[0]` | Prints `True` twice: both downloads match their published hashes. |
| 11 | `Unblock-File .\copilot-audit-backfill-v2.5.4.zip, .\copilot-insights-v2.5.4.zip` | Lets the installer and the pre-cache script run. |
| 12 | `Expand-Archive .\copilot-audit-backfill-v2.5.4.zip -DestinationPath . -Force` | Unpacks the source package, which holds the dashboard installer, to `.\copilot-audit-backfill-v2.5.4`. |
| 13 | `.\copilot-audit-backfill-v2.5.4\dashboard\Install-CopilotInsights.ps1 -PackagePath .\copilot-insights-v2.5.4.zip -SqlServer SQLPROD01` | Updates the site. It keeps its database, its `TrustServerCertificate` setting, account, bindings, administrators and the pre-cache task's time. |
| 14 | `Get-ScheduledTaskInfo -TaskName 'Copilot Insights pre-cache'` | `NextRunTime` is the next 07:00 Eastern on the server's clock. Then open a report at 30 days: a trend chart now ends with a line that starts *Shown to*, which is 2.5.3's change and shows the site is on the new package. |

On the job server again, PowerShell 7, from `D:\CopilotAudit`:

| # | Command | What it does |
|---|---|---|
| 15 | `Enable-ScheduledTask -TaskName 'Copilot audit - nightly'` | Turns the nightly task back on. |
| 16 | `Start-ScheduledTask -TaskName 'Copilot audit - nightly'` | Runs it now, to time it on this release; or leave it to tonight. Start it at least an hour after the last run's load ended: a run that finds nothing new to load refreshes nothing. |
| 17 | `.\tools\Measure-CopilotNightly.ps1 -SqlServer SQLPROD01 -LogPath D:\CopilotAudit\logs` | During the run or after it: each step's time, each stage inside the two loads, and the statements that ran longest. `-RunId` with the id of a run from before the upgrade (they are in its first list) shows that one for comparison. Read-only. |
| 18 | `.\tools\Test-CopilotDataHealth.ps1 -SqlServer SQLPROD01` | Read-only check that every load and refresh is current. Its license section now says *The SKU changes sessions and bi read are worked out for every event shredded.* |

To go back: restore the two backups, or copy the earlier release's scripts over `D:\CopilotAudit`
and run its `Install-CopilotAudit.ps1`, which puts its view and procedures back; the new table and
index stay, unused.

### Fixed
- **Every night worked out the whole license history from the records, twice.** The session build
  and the `bi` refresh each read every SKU change in the license-event database, through
  `audit.vLicenseSkuChange`, which worked them out from the events and their properties at each
  read: which records are changes, which carry the license lists, which borrow them from a record
  raised with them, which SKUs each list has. Over 4,000,000 license events in the lab each of the
  two reads took 11 minutes on one core and read 196 million pages, whatever the night had loaded
  (run on its own, with its rows sent to a client, one read took 20 minutes and wrote 15 GB to
  tempdb). The changes are now kept in `audit.LicenseSkuChange`: `audit.usp_ShredLicenseEvents` ends
  by working out those of the events shredded since they were last worked out, and of the records
  raised with them. In the lab that takes 2 to 9 seconds for a night's 44,405 events, and each of
  the two reads under half a second. The rows are the same: checked against the old view's 300,000
  rows at that size, and case by case in the tests.
- **The session build read the whole license history for every session.** It kept the Copilot
  changes in a temporary table with no index, and asked it, per session, whether the person held a
  Copilot SKU when the session began. With 154,530 Copilot changes a night's 60,852 sessions took
  10 min 48 s on six cores (an hour of CPU) for that one question; with an index, seconds.
- **A night's accessed resources could be joined by reading all of them.** The `bi` refresh takes
  the resources of the night's interactions from `audit.RawLogAccessedResource`. Once that table is
  large SQL Server samples its statistics, and a sample counts far too few distinct records in a
  key whose rows for one record sit together (68,000 where there are 11.6 million, in the lab). On
  that, the night's 220,480 interactions were joined by reading all 69,628,759 rows on one core:
  4 min 11 s, against 7 seconds when each interaction's resources are sought, which the statement
  now asks for.
- **An upgrade shredded every license record again.** `Install-CopilotAudit.ps1` read and parsed
  every record of the license-event database on every run, to write the rows already there: the
  longest step of an upgrade on a large license history. It now shreds every record only for
  `-Rebuild`, or for a database that carries no mark that a shred of every record finished. That
  is every database an earlier release shredded, once: a shred that was stopped between a batch's
  events and their properties shows in no count, so the first run of this release shreds every
  record one more time and leaves the mark, unless `-LicenseEventsShredded` says that the last
  shred did finish. The switch is not taken where the tables show otherwise (a chunk group with
  every fragment, whose document holds properties, that was never reassembled). From then on,
  records that have no event yet are shredded from the earliest of them on, and nothing else is
  read.
- **A license shred that was stopped part way could leave events without their properties for
  good.** `audit.usp_ShredLicenseEvents` commits statement by statement: stopped between a batch's
  events and their properties, or before its chunk groups are reassembled, it left those events
  with no license lists, so their SKU changes were lost until every record was shredded again. A
  shred now marks that it is running and from when it shreds (`LicenseShredInProgress` in
  `audit.PipelineSetting`), and takes the mark away when it has finished and the SKU changes are
  worked out. The next shred, the nightly's or the installer's, shreds what the stopped one was
  shredding too, whatever it was asked for. Until then sessions and `bi` read the SKU changes of
  the last shred that finished.
- **Two license shreds could run at once** in one database (a CSV import beside the installer, or
  one run by hand). One shred now runs at a time: it holds a lock, as the `bi` refresh does, and a
  second waits for it, saying so. So a mark a shred finds is always one of a shred that was stopped.
- **A CSV import could leave its earliest record out of the refresh that follows it.** The time
  that refresh starts from was the earliest added record's, rounded to the second: half a second or
  more past the second, the record fell before it. It is now the second at or before the record.
  Audit records carry whole seconds, so none is known to have been left out.

### Changed
- **`audit.vLicenseSkuChange` reads a table.** Its columns are the same, so what reads it needs no
  change; a second license database made by hand can still be any view of that name. It has one
  row per record, SKU and direction: the old view gave a change twice when a record carried the
  license lists both in its own properties and in its chunks, which no reader counted twice. The
  old view is kept as `audit.vLicenseSkuChangeFromRecords`, the rule the table is checked against.
  In an upgrade the view moves to the table only once the table's rows are there: until the
  installer has worked them out, and if that step fails, it goes on reading the records.
- **`audit.usp_RefreshLicenseSkuChange`** keeps the table, and `audit.LicenseSkuChangeRun` has one
  row per run. With no parameter it works out the events shredded since its last run began, with
  every record of their chunk groups and every record raised with any of those: a change can take
  its lists or its user from such a record, or give way to it, so a family is worked out whole.
  When more than a tenth of the events were shredded since, or with `@All = 1`, it works out every
  event. A run that fails leaves nothing behind: the next takes its events too. The shred tells it
  when it began (`@SinceShreddedUtc`), so its events are taken even if another session's run came
  in between. Only the shred writes license events; after changing them any other way, run it with
  `@All = 1`. While a shred is running or one was stopped part way, a run asked for by hand without
  `@All = 1` works out nothing: that shred's events can still lack their properties.
- **Two marks in the license-event database's `audit.PipelineSetting`.** `LicenseShredInProgress`,
  while a shred runs, holds the time it shreds from (empty: every record); one that is still there
  when no shred is running is a shred that was stopped, and its `UpdatedUtc` stays the time that
  one began, however many shreds stop after it. `LicenseShredCompleteUtc` is when a shred of every
  record last finished, or when the installer was told that one had (`-LicenseEventsShredded`).
- **A new index**, `IX_LicenseEvent_Shredded` on `audit.LicenseEvent (ShreddedUtc)`, finds the
  events shredded since the last run.
- **A SKU added and removed in the same second.** The session build took whichever of the two the
  plan met first. It now takes the addition as the later one, as the `bi` refresh does, so a
  session and its interactions agree.
- **`Install-CopilotAudit.ps1`.** `-Rebuild` also shreds every license record again, now that an
  ordinary run does not. `-LicenseEventsShredded` is new (step 8 above). Where a shred was stopped
  part way, the installer has it finished: what it was shredding is shredded again, and no more.
  And it works out the SKU changes of license events written some other way than by a shred.
- **The demo** installs the license-event procedures and works out its license changes, as it
  writes its license events directly.
- **The schema reference** ([docs/SCHEMA.md](docs/SCHEMA.md)) describes the two new tables and
  the view that keeps the rule, and catches up with earlier releases where it had fallen behind
  the scripts: `audit.CopilotBackfillRange.Source`, `ResourceAction` at 450 characters in
  `bi.DimResourceAction`, the columnstore indexes of `dash.UserDay` and `dash.ResourceDay`, and
  the key of `dash.NonHumanException`.

### Added
- **`tools\Measure-CopilotNightly.ps1`**: where a nightly run's time went. The last runs with each
  step's time; one run taken apart into the Purview download, the merge, the flatten, the shreds,
  the license SKU changes, the sessions, the report tables and the dashboard totals, each with its
  time, its share and what it wrote, from the tables each stage already fills; with `-LogPath`, the
  run's own log lines and the time between them; the statements that ran longest, from Query Store;
  and, during a run, the statement running now. It only reads, with uncommitted reads, so it is
  safe beside the task. Against databases on an earlier release it says that the license history is
  the likely cause.
- **`tools\Trace-CopilotNightly.sql`**, for the database administrator: what the task's connections
  are running at this moment, with waits, blocking and the plan as it runs; and an Extended Events
  session, `CopilotNightly`, that records every statement of the task that runs a second or longer,
  read back by procedure and by statement. In SSMS, or with sqlcmd and `-v Do=now`, `start`, `read`
  or `stop`.
- **A slow nightly run**, in [docs/OPERATIONS.md](docs/OPERATIONS.md#a-slow-nightly-run): the two
  tools, turning Query Store on, the same recording with SQL Server Profiler, and how to read the
  result: which stage or wait means what, and what to do about it.
- **The health check** (`tools\Test-CopilotDataHealth.ps1`) says how many SKU changes are kept and
  when they were last worked out, tells a license shred that is running (it holds the lock) from
  one that was stopped, and asks for the installer when the database predates 2.5.4 or no shred
  has finished a stopped one for a day.
- **Tests.** The SQL integration test checks the kept rows against the old view after a full shred,
  after a night's shred that completes a chunk group and brings the license change an *Update user*
  was raised with, case by case over 35 events for every part of the rule, at a tenth of the events
  and just over it, and through an upgrade from a database with events and no table, with and
  without the step that works them out. It makes a shred fail as it writes a batch's properties (a
  trigger stands in for a task that is ended) and checks the mark it leaves and what the mark says
  is owed, that the kept changes stay as they were though asked for by hand, that a second shred
  that stops leaves the mark's time alone, that the next shred finishes it from where it began,
  that a shred waits while another holds the lock, and that a shred's events are worked out though
  it runs on for seconds after stamping them. Through the installer it checks eleven runs: records
  not shredded yet, nothing to do, `-Rebuild`, a stopped shred finished (of a night, and of every
  record), a database with no mark shredded once more, `-LicenseEventsShredded` taken, not taken
  beside a chunk group never reassembled, a record that arrived since shredded from its own time
  on (alone, and beside a stopped shred), and an event changed by hand. The checks of the mark, its
  time, the lock, the run asked for by hand and the time a shred passes on were each run against a
  copy of the procedure broken in that respect, and failed there. It runs the trace script through
  `start`, `now`, `read` and `stop` against a three-second probe, on SQL Server 2022 in CI, and the
  profile against its own recorded run.
  `tests/Test-NightlyProfile.ps1`, in CI and the release, checks how the profile splits a run into
  stages, how it reads a log, and that it only reads.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- Every time above is the lab's: a database of 120 million interactions (40,000,000 records,
  210,000 people) with a license history made for the test, of 4,000,000 events (2,800,000
  *Update user* records that are not license changes, and 300,000 changes each raised twice and
  split in two), on one workstation with 8 cores and 31 GB, SQL Server 2025 Enterprise Developer.
  The mix of that history is an assumption. No production night was measured on this release: how
  much of a long night these three causes account for on a given tenant is what
  `tools\Measure-CopilotNightly.ps1` shows, before the upgrade and after it.
- The Purview download is as it was: the service sets its pace.
- The shred itself was not timed at that size: the lab's license history was written as events,
  not as records. The one more shred a first install makes without `-LicenseEventsShredded` takes
  what that step took in earlier upgrades.
- `-LicenseEventsShredded` is the operator's word. The installer can see one kind of damage itself
  (a chunk group never reassembled) and then shreds all the same; events a stopped shred left
  without their properties it cannot see, which is why the default is to shred once more.
- A shred that is canceled in a query window keeps its lock while that window stays open, and the
  next shred waits for it, with no limit: its log says *Another shred of the license events is
  running: waiting for it to finish.* Closing the window lets it go. A shred that fails, or whose
  process ends, lets it go itself.
- The health check's lines about a shred's mark, and `tools\Measure-CopilotNightly.ps1`, are tested
  on a computer with Windows authentication only, which CI's SQL Server does not have.
- The licensed days are still rebuilt whole every night (a minute and a half for 22 million in the
  lab), and the dashboard's org chart too.
- Five statements now ask SQL Server to seek an index and do not fall back to a scan: the kept
  changes' events by `ShreddedUtc`, by chunk group and by `CorrelationId`, their properties by
  record, and the resources of a night's interactions. If one of those indexes is dropped by hand,
  the statement fails (error 8622) until `Install-CopilotAudit.ps1` creates it again.
- A full `bi` rebuild and a full session build were not timed again at 120 million interactions.
  Each month of a full `bi` rebuild now seeks its resources as a night does: for one month of the
  lab's (3.4 million interactions, 5.9 million resources) that step took 57 seconds sought against
  5 min 10 s left to the optimizer, with the table in memory; with it on disk it was not timed.
- A session built before this release keeps the license flag it has; the same-second rule applies
  to sessions built from now on, and `-Task RebuildSessions` applies it to all.
- `tools\Trace-CopilotNightly.sql` was run on SQL Server 2025 here and on SQL Server 2022 in CI,
  not on 2017 or 2019. The plan as a statement runs needs 2019 or later, or trace flag 7412.
  `tools\Measure-CopilotNightly.ps1` connects with Windows authentication only, as the health check
  does.
- The SQL Server Profiler steps were written from Microsoft's documentation and were not run.
- As for 2.5.1 to 2.5.3, the installers were not run on Windows Server with IIS for this release.
  The dashboard's code is 2.5.3's; the UI audit was run again at 30 days on the demo, whose license
  history now comes through the kept table.
- The Power BI model is unchanged in this release, so it was not opened in Power BI Desktop for it.

## [2.5.3] - 2026-10-04

Daily trend charts no longer end on days whose records may still be arriving. At 7, 14 and 30 days a
chart is drawn to two days before the last record's day, and says so in a line under it.

To upgrade: install the dashboard package over 2.5.2 or 2.5.1 with this release's
`dashboard\Install-CopilotInsights.ps1`. Nothing in SQL or in the job server's scripts changed since
2.5.1, so a database and a job server on 2.5.1 are ready for it: `Install-CopilotAudit.ps1` need not
run, and nothing is rebuilt. From 2.4.12, first upgrade the databases and the job server as for
2.5.1, with this release's packages, then install this dashboard. No KPI, table, digest or data API
figure changes; only which days the daily charts draw.

### Changed
- **A daily trend stops two days before the last record.** At 7, 14 and 30 days, every trend chart,
  column chart, heatmap and sparkline is drawn to the day two days before the last record's day:
  with records to 4 October, to 2 October. Purview can deliver a record up to 48 hours after the
  event, which is why each nightly load reads the last 48 hours again. Until it has, the two newest
  days may not all be in, so a daily line ended in a drop that was the load and not the use: with a
  load that had reached 07:00 on a Saturday, that day's point was a few hours of a weekend.
  The last record's day is the last day with any record, today's first hours included where the
  load has reached them; where it has not, two days of the period are held back, not one.
- **The chart says so, on the page.** A line under each such chart reads, for example, *Shown to
  2 Oct. Records from the last 48 hours may not all be in yet, so the newest days are left out.* It
  is part of the chart, not behind an information icon, so a chart copied out still carries it. A
  table with a trend in each row (Apps, Agents, Leadership › Organization) has the same line under
  it, and the note behind each chart's information icon says it too.
- **What does not change.** The days held back still count in the KPIs, the tables and the digests,
  which run to the last complete day as before, and the data API's trend still has every day of the
  period. Weekly trends (90 days or more) are as in 2.5.2: whole weeks, each drawn once its Friday
  is loaded.

### Added
- **Tests for it.** The dashboard's tests check that with records to 4 October a daily trend at 7,
  14 and 30 days is drawn to 2 October and keeps every day as a row for the totals; that a load which
  has not reached today holds back two days of the period; that weekly trends are unchanged; and
  that a line chart, a column chart and a heatmap carry the line under them, also when drawn again
  at another width.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- The two days are counted from the last day with any record, not from the hour the load reached. A
  load that reaches only the first hours of a day still makes that day the last record's day.
- Weekly charts are not held back: on a Saturday morning the week to Friday is drawn, though a late
  record for its last day or two can still raise it at the next load.
- Adoption › Drops and spikes and its alert still look at every day up to the last complete day, so
  a day that is only partly loaded can show there as a drop.
- Page speed was not measured again at 120 million interactions. The one query that changed runs on
  every request and now also reads the last day with a record: it took 10 microseconds there.
- As for 2.5.1 and 2.5.2, the dashboard installer was not run on Windows Server with IIS for this
  release; the site ran under Kestrel on a Windows 11 workstation for the UI audit.
- The Power BI model is unchanged in this release, so it was not opened in Power BI Desktop for it.

## [2.5.2] - 2026-10-04

Weekly trend charts no longer end in a drop that is only the calendar. A chart of 90 days or more
draws whole Saturday-to-Friday weeks only: it ends on the last week that is over, not the one under
way, and starts on the first week the period covers in full.

To upgrade: install the dashboard package over 2.5.1 with this release's
`dashboard\Install-CopilotInsights.ps1`. Nothing in SQL or in the job server's scripts changed since
2.5.1, so a database and a job server on 2.5.1 are ready for it: `Install-CopilotAudit.ps1` need not
run, and nothing is rebuilt. From 2.4.12, upgrade the databases and the job server as for 2.5.1,
with this release's packages, then install this dashboard. No KPI, table, digest or data API figure
changes; only which points the weekly charts draw.

### Changed
- **A weekly chart draws whole weeks only.** Periods of 90 days or more trend by Saturday-to-Friday
  week. The last week was drawn while it was under way, and the first when the period started after
  its Saturday. Each counted a few days against the other weeks' seven, so every weekly line ended
  in a drop: on a Saturday, the last point was the people of that one Saturday. A week the period
  covers only in part is now left out of every trend chart, column chart, heatmap and sparkline over
  weeks, with any event marked in it. A weekly chart so starts at the first whole week and ends at
  the last Friday with data, up to six days before the period does. Those days still count in the
  KPIs, the tables and the digests, which cover the whole period as before. The data API's trend
  still has every week of the period, the first and last possibly partial. The note under a weekly
  chart says so. Daily trends (periods up to 30 days) are unchanged.

### Added
- **Tests for it.** The dashboard's tests check that a line, columns, a heatmap and a sparkline over
  weeks draw the whole weeks only, with their events moved to match; that a period marks the weeks
  it covers only in part (the 180 days to Saturday 3 October 2026 start on a Tuesday and end on a
  Saturday); that the trend's rows keep those weeks for the totals; and that a heatmap's column
  labels stay inside the chart.

### Fixed
- **A heatmap's column label no longer runs past the chart's right edge.** A heatmap labels every
  few columns, counting from the first. When the last column was one of them, its label ran past
  the edge: over the last of 25 weeks, "w/e 2 Oct" by 5 pixels. Such a label is now moved in until
  it is whole inside the chart, and left out where that would crowd the label before it.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- A week shows on the weekly charts once it is over: on a Thursday, they end at the Friday before,
  and the days since show only in the KPIs and the tables.
- Page speed was not measured again at 120 million interactions: no query changed, only which of the
  points already read a chart draws.
- As for 2.5.1, the dashboard installer was not run on Windows Server with IIS for this release; the
  site ran under Kestrel on a Windows 11 workstation for the UI audit.
- The Power BI model is unchanged in this release, so it was not opened in Power BI Desktop for it.

## [2.5.1] - 2026-10-04

Trend charts show each day and week as it was again, and every report is ready before the working
day starts. 2.5.0's 28-day moving average is gone from the trend charts. Adoption rate stays the
one rolling figure, as it has been since 2.4.9. Everything else 2.5.0 brought stays. A page from
memory no longer waits 0.4 seconds to count the people in each team, and a new script, scheduled by
the dashboard installer, builds every report page ahead at 07:00 Eastern Time each day.

To upgrade: install the dashboard package over 2.5.0 with this release's
`dashboard\Install-CopilotInsights.ps1`, which copies the pre-cache script into the site and
schedules it. Nothing in SQL changed: `Install-CopilotAudit.ps1` need not run, and nothing is
rebuilt. No KPI, table, digest or data API figure changes; only the points of the trend charts do.

### Changed
- **Trend charts show each day or week as it was, as before 2.5.0.** The 28-day moving average is
  gone from every trend chart, sparkline and heatmap that had it. A point is that day's or that
  week's own count again, a share is that day's or week's own share, and a chart reads only its
  period. The *28-day average* tag, the *(as counted)* lines and the notes about the average went
  with it. A weekly trend's first and last week may be partial again, and say so.
  **Adoption rate is unchanged.** It is still the share of Premium license holders who used Copilot in the 28 days
  up to each point (since 2.4.9), so a weekend or a holiday does not dip it. Its first 28 days of
  data read low.
- **Everything else in 2.5.0 stays:** the filter bar shows only the controls that change a page,
  Admin › Health has no *CSV import* step, Admin › Value names opens on the values seen most, the
  AD export reads the country from `c` and the department from `-DepartmentAttribute`, departments
  hold 200 characters, the read-only health check, the type names on Labeled content by unit and the
  order of the levels on Workforce.

### Added
- **A daily pre-cache.** `dashboard\Invoke-InsightsPrecache.ps1` asks the site on its web server to
  build every report page again, for the whole organization at every period, reading each query
  afresh, so every result is new, and kept for its full time, when the working day starts. Whoever
  opens a page during the build gets the result kept before, so nobody waits. The site then builds
  each page once more from memory and times it. The script waits for the answer, logs it to
  `precache\precache.log` in the site's folder, and exits 0 (built, every page from memory in under
  a second), 2 (built, with the pages that took longer named) or 1 (not built, and why). Admin ›
  Health › *Report speed* shows the last one.
  `Install-CopilotInsights.ps1` copies the script into the site's folder and schedules it as
  *Copilot Insights pre-cache*, every day at 07:00 Eastern Time (EST in winter, EDT in summer)
  whatever zone the server's clock is in, as LOCAL SERVICE. `-PrecacheAt` and `-PrecacheTimeZone`
  change it, `-PrecacheAt ''` removes it, and a later run keeps the time it has. The script asks
  through a file in the site's `precache` folder, which the installer lets the app pool and LOCAL
  SERVICE change, so it needs no sign-in to the dashboard or any role. A build the site is already
  doing gives way to it. Run it by hand to build every page now, after a restart for example.
- **Tests for what this release changed.** `tests/Test-Precache.ps1`, run by CI and the release
  workflow. It checks that the task's triggers start exactly one run a day at 07:00 Eastern on
  every day of a year, from a server whose clock is in Eastern Time, UTC, London, the US west coast
  or Tokyo. It also checks the time format, what the script says and its exit codes, and how the
  installer, the script and the site fit together. The dashboard's tests check that no report page
  averages a trend and that Adoption rate stays a rolling 28 days.

### Fixed
- **A page from memory no longer waits 0.4 seconds for the team list.** Every page's *Look inside a
  team* list shows the parts below the manager shown that reach the minimum group size, counting the
  enabled people in each (2.4.12). That count ran on every request, from memory or not: for the top
  of an organization of 210,000 it took 0.4 seconds a page. It is kept with the report data now,
  under the same data stamp, and counted again only when the org chart is rebuilt; so is the size of
  a part asked for. Who the viewer is and what they may open are still read from the database on
  every request. At 120 million interactions a report page from memory takes 0.01 seconds at the
  median and 0.06 at most, where it took 0.42 and 0.77.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- Measured on the lab's 120-million-interaction database (210,000 people) with SQL Server 2025
  Enterprise Developer (8 cores, MAXDOP 6), the site on the same machine: every report page for the
  whole organization at every period came from memory in 0.06 seconds at most, and a page inside a
  part of 70,000 people in 0.08. Building every page ahead took 10.5 minutes; the pre-cache, with
  other work on the server, 14. On Standard Edition the build takes longer, and so does a page not
  yet built. DEPLOYMENT.md, *What has run in the lab*, has the figures.
- The pre-cache builds the whole organization's pages, which the top of the organization, their
  direct reports and Organization holders see. A page inside a manager's part of the organization,
  and a page with a choice (one app, one agent, a sorted or paged list), is kept from the first time
  someone opens it, as before, and that first visit reads the database. Inside the part of 70,000
  it took 0.62 seconds at the median and 7.7 at most (the Overview at 365 days); a page with a
  choice, up to 5.1 seconds.
- The installer's new step and the scheduled task as LOCAL SERVICE were not run on Windows Server
  with IIS. The script and the site were run together, by hand, on a Windows 11 workstation with
  the site under Kestrel.
- The Power BI model is unchanged in this release, so it was not opened in Power BI Desktop for it.

## [2.5.0] - 2026-10-03

Trends that read as trends, and a dashboard that shows only the controls that matter. Every trend
chart is now a 28-day moving average, so a weekend or a holiday no longer dips a line, and says
so. Admin › Health drops its *CSV import* step, Admin › Value names opens on the values seen most,
and a directory that keeps the department in a custom attribute loads without an edit to the
script. The read-only health check is new, and no longer cries wolf.

To upgrade: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once, and install the
dashboard package over 2.4.12. The installer widens `audit.UserDirectory.Department` to 200
characters (the nightly directory load would too); nothing is rebuilt, and no KPI, table or digest
figure changes. If your directory keeps the department in another attribute, set
`DepartmentAttribute` in `copilot-audit.settings.psd1` first, or pass `-DepartmentAttribute` to
`Install-CopilotJobServer.ps1` (see *Added*).

### Changed
- **Trend charts show a 28-day moving average, so a weekend or a holiday no longer dips a line.**
  Each point is the average of the 28 days up to it: a day and the 27 before it for a period of 30
  days or less, a Saturday-to-Friday week and the three before it for a longer one. A share or a
  rate (the Chat and agent share, the labeled share, sessions with a follow-up, messages per
  prompt, the signal rate by unit) is worked out over the whole window, the numerators over the
  denominators, so a quiet day weighs little and the figure agrees with the period's own. The
  charts read the 27 days (three weeks) before the period too, so the first point has its whole
  window; a week not yet over is left out and its point is blank. It covers the trend charts,
  sparklines and heatmaps of the Overview, Organization, Apps and agents, Board pack, Use cases,
  Funnel and trend, Usage by license, Agents, Apps, Build and publish, Security, Compliance, Models
  and web search, Engagement, License inventory, Demand for licenses, Countries and offices,
  Working patterns, Agent hand-offs, Conversation depth and Copilot controls. Every chart that
  averages says so beside its title, in a *28-day average* tag, and in its note; a table's trend
  column says so in its heading, and a line that is a count at a moment, such as the license holders
  on the Overview, says *(as counted)*. A test fails if a page averages without saying so. Not
  averaged: the licenses held (a count at a moment, which an average would only lag), Adoption rate
  (already a rolling 28 days since 2.4.9), the weekday and hour heatmaps, retention and cohorts, the
  forecast and the license pool. Every figure over the period, the KPIs, the bars and the tables,
  stays the period's own sum, and the data API and the digests keep the days and weeks as measured.
  People per agent keep the minimum group size: a point is shown where the average is at least the
  minimum, which means at least that many different people used it in the window. The first 28 days
  of the data read low, with fewer than 28 days behind them, as Adoption rate does.
- **Admin › Health no longer has a *CSV import* step.** Loading from Purview exports is mostly a
  first-time job, so its row in the Pipeline table, a *Not used* line on nearly every site, is
  gone. *Audit download* stays, and `tools\Test-CopilotDataHealth.ps1` still reads CSV imports.
- **Admin › Value names lists a column's values most seen first.** It opened with the unnamed
  values first, which for a column such as resource types or apps put rare values above the ones
  every report shows. *Unnamed first* is still one choice away in the sort list.
- **A report shows only the filter-bar controls that change it.** Every page now says whether the
  period and the part of the organization (*Look inside a team*) matter to it. The License pool,
  the Group overview and the Person record have no team list, as the tenant's seats, each tenant's
  whole organization and one person do not change with it, nor the *Showing* path beside it; a
  page that follows neither shows no filter bar. Pages with a window of their own already had no
  period box; three said it wrongly and now say what they cover: the Forecast (the last 52 weeks,
  not all history), Retention by license month (the licenses held today) and Retention and habit
  (20 weeks, not 12). A test fails if a page that says a control does not matter uses it.
- **The AD export takes a user's country from `c` when `co` is empty.** It reads `co`, else the
  English name of the two-letter code in `c` (CA is Canada), so a directory that sets only `c`, as
  one provisioned by an identity manager often does, no longer loads every country empty.
- **`audit.UserDirectory.Department` holds 200 characters.** It held 64, AD's limit for
  `department`, and a custom attribute can be longer, which would have failed the whole nightly
  directory load. The next load widens an older table; a department over 200 characters is cut and
  counted in the log.

### Added
- **A read-only health check.** `tools\Test-CopilotDataHealth.ps1` reads both databases and says
  what is loaded and from where (CSV files or API loads, and any gap between them), what is owed
  or behind (flattening, sessions, `bi`, the dashboard), whether the license database holds
  Copilot Studio's operations and has shredded them, and which agents have no maker or owner. It
  ends with what to run, in order. RUNBOOK section 5g says how to read it, and how to rebuild
  everything from the stored records without searching the audit log again.
- **The department can come from another AD attribute.** `tools\Export-UsersWithHierarchy-ToSql.ps1
  -DepartmentAttribute extensionAttribute8, department` reads the first attribute with a value, so a
  directory that keeps the department in a custom attribute needs no edit to the script. Set
  `DepartmentAttribute` in `copilot-audit.settings.psd1`, or pass `-DepartmentAttribute` to
  `Install-CopilotJobServer.ps1`, so the nightly run reads the same; a tenant can have its own. The
  load says how many people have a department and a country, and warns when no one has a
  department: AD returns nothing, with no error, for an attribute the account may not read.
- **Tests for what this release changed.** `tests/Test-DataHealth.ps1`, run by CI and the release
  workflow, takes the health check's own functions and closing block from the script and tests
  what it says at the end, how it finds a gap in coverage, that a license record counts with or
  without its trailing period, that its license operations are the pipeline's, and that it only
  reads. The dashboard's tests hold the 28-day average (its windows, its rates, the minimum group
  size, where a trend query starts), that every page that averages says so, the filter bar, the
  Health step, Value names' first sort, Labeled content by unit's type names and the order of the
  levels.

### Fixed
- **The health check no longer warns that a license database holds "other operations" when it
  holds license events.** Entra records an operation with a trailing period (`Update user.`),
  which `audit.usp_ShredLicenseEvents` strips and the check did not, so every license record
  counted as another operation and the warning asked whether `-LicenseDatabase` was the right
  database. It strips the period the same way now. A record that is neither a license nor a
  Copilot Studio operation still counts as other, and no longer also counts as a license record.
- **The health check no longer says every check passed when it did not look at everything.** Its
  closing line printed whenever no command was to run, even after a section stopped, after the
  license database could not be opened, or after warnings. It now says how many checks did not run
  to the end, or how many warnings need a look, and says every check passed only when none did.
- **The health check no longer says it takes no lock.** It reads uncommitted data, so it takes no
  row or page locks, but it still holds a schema-stability lock while a query runs: a query on a
  table the nightly run is truncating waits for it. The script's description and RUNBOOK section 5g
  say so. Two unused variables are gone.
- **Labeled content by unit names resource types as the other pages do.** *Resources read, by type
  and label* showed each type as the audit log records it (`CITATION`,
  `http://schema.skype.com/HyperLink`) even after Admin › Value names gave it a name, while Apps,
  Usage by license and Compliance showed the name. It shows the name too now, and its note says
  where type and label names are set.
- **Workforce › By level in the organization lists the levels in order.** It sorted the names as
  text, so Level 10 and Level 11 came before Level 2. Levels are in numeric order now, 2 to 9 and
  then 10, 11, 12; a name that is no level follows the last, and the combined bar of smaller groups
  stays at the end.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- A trend reads the days before its period, 27 or three weeks, so its first point has its whole
  28-day window: a 30-day period reads 57 days of the trend's tables, a 7-day period 34, and a
  365-day period about 6% more. This was tried on the demo database (180,000 interactions), not
  at 40 or 120 million, where the page times in DEPLOYMENT.md, *What has run in the lab*, were
  measured on 2.4.11. If a trend page is slower than it was on a large install, the period it was
  slow at is the thing to report.
- The Power BI model is unchanged in this release, so it was not opened in Power BI Desktop for it.
  Its charts are not moving averages: only the dashboard's trends are.

## [2.4.12] - 2026-10-03

Every finding of an adversarial review of 2.4.11, 107 of them: the privacy rules hold on every
page, digest, extract and API call; a re-run can no longer empty the audit table or count
interactions twice; a slow mail server can no longer stop the site; the license scripts carry
only plain sign-ins; only one run works on a database at a time; refreshes that fail are made
up; several tenants and several web servers each act on their own; and the installers keep
what they are not given again. Two 2.4.11 regressions are put right. A second review, of these
fixes, found 26 more, every one fixed but two noted under *Known limits*: no part of the
organization, chart, digest or Power BI view now rests on fewer people than the minimum.

To upgrade:

1. Disable the nightly task. Before you start, check Admin › Directory quality › *No SID
   recorded*: from 2.4.12 the people it lists cannot sign in until their SID is loaded or their
   account is mapped in `Insights:IdentityMap` (see *Changed*).
2. Back up the databases, replace the scripts, and run `Install-CopilotAudit.ps1 -Dashboard`
   once, adding `-ReportingAccount` with the Power BI gateway's account so it can read the `bi`
   views and no longer the tables under them. With several tenants, run it for each tenant's
   databases too (OPERATIONS.md, *Upgrades and renewals*). The installer counts once that every
   record has been flattened (minutes at 40 million records), and reads the agent ids of other
   apps' records once; only when some gain one does it rebuild `bi` and the rollups.
3. Run `.\tools\Invoke-CopilotMaintenance.ps1 -SqlServer SQLPROD01 -Database CopilotAudit -Task
   RefreshDashboard` once for each tenant's database (its `-Database`), so the rollups of labeled
   content and blocked sites count interactions, not resources.
4. Install the dashboard package over 2.4.11. A re-run now keeps what it is not given, so
   `-PackagePath` and `-SqlServer` are enough. With more than one web server, set
   `Insights:DataProtectionKeysPath` to a share first (DASHBOARD.md, *Several web servers*), and
   point scheduled extracts at a share.
5. Take the new Power BI model into yours (it carries its refresh policy and an Organization
   role that now covers every table). Don't publish the copy in `powerbi\`: it points at
   `localhost` and has none of your pages or measures. Write the release's model beside your
   working copy with `python powerbi\generate_model.py --out D:\PowerBI\CopilotInsights-new`,
   bring the changes across in Power BI Desktop (DEPLOYMENT.md, step 15; OPERATIONS.md, *A new
   Power BI model*), publish your working copy, then refresh it in full (DEPLOYMENT.md, step 16,
   item 4). Desktop loads the whole history before it publishes, since `RangeStart` and
   `RangeEnd` span every date: on a large database, narrow them first.
6. Enable the nightly task.

Two new columns (`audit.CopilotLoad.DerivedRefreshedUtc`, `audit.CopilotCsvImport.DerivedRefreshedUtc`)
and a database role for reporting accounts (`CopilotReporting`), all added by the installer.

### Fixed
- **A report can no longer be narrowed to one person.** Any sign-in in `?org=` was taken, so
  every page without a role, and `/api/v1/usage`, became a named person's use, hours of the day
  and, on the board pack, their security signals. A part of the organization other than the
  viewer's own is now shown only when it holds at least the minimum group size; the "Look
  inside a team" list offers only those; a page asked for a smaller one shows the viewer's own
  part with a note; the data API refuses it, and a digest set up for it is not sent.
- **"Smaller groups" is never one person.** Every breakdown folded the groups under the minimum
  into one row without checking that row reached it: a manager's own direct unit, or a single
  small department, came out under that name, the head of the organization among them. Lists
  that left small groups out beside a total gave them back by subtraction. One rule now serves
  every page, digest, chart and API call: when the small groups together are under the minimum,
  the smallest groups shown join them.
- **Breakdowns that skipped the minimum.** `/api/v1/value` returned every department, down to one
  person; it folds them as the page does. Workforce showed a one-person Managers group, and its
  job-title chart used 15 as the minimum. The people who used one agent are counted only at the
  minimum or more on every page (Agents in use, Agent detail, Agents costing credits, Apps and
  agents, Agent hand-offs) and in the weekly app extract, as Agent inventory already did.
- **License action outcomes keep to the viewer's scope.** The page and its CSV read every export
  ever made, so a manager with the Licensing role saw whom anyone had exported, organization-wide.
- **Privacy mode covers the named lists on pages without a role.** Demand for licenses, Agent
  detail, Who made the changes and the people who worked with labeled content named people to a
  role holder with privacy mode on; a personal OneDrive's address, which names its owner, is no
  longer shown either. A test now finds any role check on such a list that does not also check
  privacy mode.
- **Privacy mode no longer names managers.** Units are named after their managers: in privacy
  mode they go by the manager's department, are not links, and nobody can open a manager's part
  of the organization by name; `/api/v1/units` leaves out their sign-ins; a digest for a
  manager's part is not sent, and a target for one is shown by its department.
- **Privacy mode fails closed.** A failed read of the setting (a failover, a missing grant) was
  taken as "off" for a minute, on that server, for pages and emails alike. Only a database from
  before the setting is off now; any other failure is on, logged, and read again in seconds.
- **`/api/v1/usage` and `/api/v1/units` keep to the section roles.** They gave the jailbreak,
  injection and blocked counts that `/api/v1/security` refuses without the Security role, and
  the labeled-content counts of the Compliance section. Those fields are now empty without the
  role. DASHBOARD.md's table of endpoints names the roles the code requires.
- **Finalize no longer empties `audit.CopilotAudit`.** Its guards read only the window table, so a
  re-run after staging was dropped (as finalize itself advises) or purged dropped the audit table
  and rebuilt it from nothing, saying "Coverage verified". It now refuses unless staging holds
  every row the windows loaded, leaves a mark when it finishes, and a backfill run again over a
  completed range leaves finalized tables alone, so `-History` carries on past them after a
  later step failed, or after the nightly has merged a load.
- **A mail server that does not answer no longer stops the site.** A timeout is an
  `OperationCanceledException`, which every catch on the mail path let through as if the site
  were stopping, so the background service failed and .NET stopped the site, again after each
  restart. A timeout is now a failed send, logged and retried; the Exchange Online token request
  waits 30 seconds, not 100; and a background service that fails is logged without stopping the
  site.
- **The license scripts carry only plain sign-ins.** PowerShell also ends a quoted string at the
  curly quotes, and Windows PowerShell 5.1 reads a file without a byte order mark as
  Windows-1252, where some letters' bytes are curly quotes: a sign-in from a directory that does
  not check them could run commands on the administrator's machine. A script now takes only
  sign-ins in the characters Entra allows (the rest are left out, and it says how many; the bulk
  file lists them), its group and SKU ids only letters, digits and hyphens, and every script
  file starts with a byte order mark.
- **Re-running the job-server setup keeps its settings.** It kept only its own keys, and only
  values that were not empty: `EmployeeTypes = @()` went back to EMP and NONW, `IncludeLeaveDates`
  was dropped, a blank license database became `CopilotLicenseEvents`, and a task moved with `-At`
  went back to 02:00. Every saved setting is kept now, empty ones too, `-EmployeeTypes @()` can
  be given, and the task's time is saved.
- **A first flatten stopped part way is finished.** The installer took any flattened row as "built",
  so a first flatten that stopped, or a nightly that flattened only its own days, left the rest of
  history unflattened for good. A flatten of every record now leaves a mark when it finishes; a
  database without one is counted once, given the mark when every record is flattened, and
  flattened and built in full when some are not.
- **Maintenance reads the right license history.** `Invoke-CopilotMaintenance.ps1` defaulted to
  `CopilotLicenseEvents`, the first tenant's, so another tenant's rebuild read that tenant's
  license history, and its nightly then failed every night. With no `-LicenseEventDatabases` it
  now reads what the database was last built with, and says which.
- **Agents › Build and publish keeps an agent's alias and owner** (a 2.4.11 regression). It found
  the agent by its name, which was its schema name until 2.4.11 named agents as the log does; it
  now finds it by its id, and shows the log's name where no alias is set.
- **Agents named only by `AgentId` keep their history** (a 2.4.11 regression). Another app's records
  that carry an agent's id (Copilot Chat running a declarative agent) are keyed on it, which 2.4.11
  read only from its upgrade night on. The installer reads those records once, from the apps that
  carry one, and rebuilds `bi` when any gain an id.
- **`Install-CopilotAudit.ps1` runs in Windows PowerShell 5.1** without `-ReportingTimeZone`: it
  stopped at a .NET 6 property, before any rebuild ran.
- A digest that may not be sent as set up says why, in its status, Send now and the preview.

- **Targets keep to the part of the organization a report covers.** Only Adoption › Targets
  filtered them. The Board pack, `/api/v1/targets` and a manager's Adoption digest listed every
  target, the whole organization's and other executives' parts, to people who may see neither.
  One rule now serves all four. A target for a part smaller than the minimum group size shows no
  figures, except to that manager.
- **The Board pack's seats bought and assigned are for those License pool shows them to.** Every
  viewer of the board pack, scoped or outside the directory, saw the tenant's pool. It is now
  shown to the whole-organization view and the Licensing role, marked as the whole tenant's. A
  manager's Licensing digest leaves the pool out too.
- **License pool and Budget and renewal are the tenant's in every figure.** For a viewer with
  the Licensing role and their own part only, they set that part's use, revocations and upgrades
  against the tenant's seats: 36 used of 1,269 assigned, and a renewal figure that was neither.
- **The period before is compared only where the data covers it.** A 180-day period on 182 days
  of data was set against the two days before it, so the Scorecard and the Board pack read
  "+3997%". The Scorecard, the Board pack, the Leaderboard and the digests now say there is no
  full period before, and when the data starts.
- **The license cost of a period is the licenses held each day.** It was today's licenses times
  every day of the period, so a rollout, or a period reaching back before the licenses, was
  charged in full. On the demo data the return on license cost fell from 3.6× to 1.1× between
  180 and 365 days, on the same value.
- **A month is scaled from the days the data covers.** Better with a license, Better on
  pay-as-you-go and Agents costing credits divided by the period's length, so a 365-day period
  over 182 days of data halved everyone's credits a month and dropped people from the lists.
  Engagement counted working days from 1 January of the first year with data.
- **Licenses on disabled accounts exports the part shown.** Its file and script were built from
  the bare address. A division's 5 accounts on the page became the organization's 27 in the file
  and in License action outcomes.
- **License exports are buttons, not links.** Each export records the people it names and writes
  an audit entry, and it was a GET. A link opened by a Licensing role holder could record an
  export in their name. The exports now post with the page's anti-forgery token.
- **An export is recorded whole or not made.** The record was written a thousand people at a
  time and any database error was ignored, so a timeout gave out the whole file with part of it
  recorded, or none. It is now one statement: if it fails, the download fails and can be tried
  again. Only a database without the table goes on without the record. A repeat of the same
  export that day is recorded once.
- **The Leadership and manager digests rank adoption as the Overview does.** They applied the
  minimum to a unit's people, not its license holders, and sent a team of twelve with one
  license holder as "12 | 1 | 100%". Units under the minimum of license holders are now one
  combined row.
- **The data API's list of endpoints keeps to the API's rules.** `/api/v1` answered with the API
  turned off and to anyone outside the dashboard's levels, and was not in the audit log.
- **Headline figures no longer drop to 0 on an empty page.** Better with a license, Better on
  pay-as-you-go and Agents costing credits read their totals from the page's first row, so a
  search that matched nobody, or a stale page number, showed 0. Upgrade, train or revoke lost
  its count and its files the same way. The pager no longer reads "4,999,951–10,568 of 10,568",
  and Previous leads back to the last page.
- **CSV exports carry what the page shows.** A cell the page builds as formatted text exported
  empty, so Flagged interactions came without their signals, Agents costing credits without the
  agent's name, and Budget and renewal without the days to renewal. Each now exports its text; a
  column of buttons still exports nothing.
- **Negative figures in a CSV are numbers.** The formula guard put an apostrophe before every
  negative value, so a spreadsheet read '-28.68 as text and left it out of its totals. Numbers
  in page exports and scheduled extracts are now written as numbers; text that would start a
  formula is still guarded.
- **What is not in the audit log is not served.** A failed audit write was logged and the page,
  file or API answer went out anyway. A full log or disk, a read-only database or a missing
  grant removed the trail silently, and an org= value longer than its column did it on demand.
  Values are now cut to their columns, a failed write is tried again, and the request is then
  answered 503 with the reason. On the data API, an org= naming no one in the directory is
  nobody.
- **Several web servers can share their form keys.** Each server kept its own keys, so behind a
  load balancer a form drawn by one server and posted to another was refused (HTTP 400), and the
  message after a save was lost. Insights:DataProtectionKeysPath names a share for every
  server's keys, protected for the site's domain account or with
  Insights:DataProtectionCertificate. A site that cannot protect them does not start, and its
  log says why. DASHBOARD.md has a new section, Several web servers.
- **A huge page number no longer breaks a list.** From p=42949674 the offset overflowed into a
  negative OFFSET, and every paged list answered 500, unaudited. The page number is now capped.
- **Long non-human rule lists are refused before anything is saved.** The form accepted 1,000
  characters for a column that holds 400, so a long list failed in SQL Server after the boxes
  before it were saved, with no audit row. Each list is now held to 400 characters, with a clear
  message.
- **Group overview reads grants from the database.** It settled each tenant's viewer from cached
  grants, so a revoked Organization grant kept showing that tenant's whole organization for up
  to 12 hours.
- **The report cache is bounded.** Every new search or page number stayed in memory for 12
  hours, and each data change left the whole previous set behind. The cache now keeps at most
  Insights:QueryCacheEntries results (20,000) and drops a tenant's results as soon as its data
  changes.
- **Cached pages follow the whole license read.** Only the license pool was watched, and it is
  written first, so pages cached during the read kept yesterday's licenses and service-account
  groups when no refresh followed. Every table the read writes now counts.
- **The pages are built ahead when they need it.** A pipeline run's first row threw away every
  cached page and started a build before any data had changed; a run now counts when it ends.
  And nothing was built again when the night's results expired 12 hours later; the pages are now
  rebuilt then too.
- **Admin > Health describes the cache as it is.** It still said the lists edited all day always
  read the database; since 2.4.11 they are kept under a version of their own.
- **The last complete day is cut in the reporting time zone.** It used SQL Server's own date, so
  with the server on UTC and days in Eastern Time, a day still loading counted as complete from
  8 p.m. Every period ended on it, and the security and drop alerts judged it once and never
  again.
- **Settings apply on every web server from the next page.** Privacy mode, the minimum group
  size, Reports shown and the level limit were kept for a minute on each server, and a save
  cleared them only where it was made. They are now read once per page; digests and alerts still
  read them at most a minute old.
- **Several web servers are documented.** Each server keeps its own report cache and builds its
  own pages. The guide now says so, and recommends session affinity and a shared key folder.
- **A follow-up says what it counts.** Sessions with a follow-up were explained as the person
  replying to Copilot, but they count any two prompts less than an hour apart on one day, in any
  app. Engagement and Adoption now say that.
- **A form acts on the tenant its page showed.** With several tenants, a post went to whichever
  tenant the switcher's cookie named when it was sent, so with another tenant chosen in a second
  tab, Remove on one tenant's Admin › Access removed the other's grant with that number. A form
  now names its page's tenant, a post never changes the switcher, and a post that names no
  tenant changes nothing.
- **Run the checks for every tenant runs only where you are an administrator.** An administrator
  of one tenant ran the round in every tenant and read back their results; each other tenant now
  has the run in its own audit log.
- **A digest preview needs the digest's role and is audited.** Any administrator could preview
  the Security, Licensing or Adoption digest without that section's role, and nothing was
  recorded. Preview and Send now need the role the section's pages need, and every preview is in
  the audit log.
- **Stored secrets can be entered again after a restore to another instance.** The database
  master key's password was thrown away, so on another SQL Server instance the secrets could be
  neither read nor stored again, and re-running the installer kept the keys that could not be
  opened; saving ended on the error page. The installer now makes the keys again and removes the
  secrets it cannot read, and a secret SQL Server cannot store is refused in words.
- **Schedules on the days the clock changes.** A digest or extract set in the hour the clock
  skips threw, which stopped every check after it until the next day (a week for a weekly one),
  and one in the hour it repeats was sent about 13 times. The skipped hour now goes when the
  clock reaches the other side, and the repeated hour goes once, the first time round.
- **A stored password goes only where it was entered for.** An administrator could point Admin ›
  Email at a server of their own, leave the password empty, and have the site sign in there with
  the stored mailbox or relay password, in clear text with security None. The password is now
  sent only to the server, port, security and user name it was typed in with; change any of them
  and type it again. Email saves are audited with old and new values.
- **Alerts and digests are marked sent before they go.** They were marked after the email, so a
  database that could be read but not written (a full log) sent the same digest or alert every
  five minutes, and two web servers whose lock had slipped could both send it. A webhook log
  that cannot be written no longer has the alert sent again.
- **An alert email that fails is tried again.** It was marked raised whatever happened, so a few
  minutes of mail-server trouble lost that day's security or pipeline-failure email for good.
  With no webhook to take it either, it is emailed again an hour later, three tries in all.
- **A manager digest cut off by a restart is sent later.** A stop during a manager's digest left
  it "being sent" for good, and that manager never got that period's digest, with nothing to say
  so. The claim is given back, and a message on its way is no longer cancelled part-way.
- **The Exchange Online token answers only its own secret.** It was kept under the tenant and
  app id alone, so an administrator of another dashboard tenant who typed in those ids with any
  secret was handed it, and a mistyped new secret passed Send a test for an hour.
- **Teams alert cards show text as text.** A card read its lines as Markdown, so an agent named
  `[Approve](https://…)` became a link in the alert channel.
- **Value names keeps a name with a comma or semicolon whole.** A mapping file saved again in
  Excel lost the quotes around such a name, and the upload cut it there and stored its tail as
  the note. A line with more cells than it should have is now refused.
- **The audit log is kept at least a year.** An administrator could set its retention to one day
  and apply it, erasing the record of their own actions. It is 0 (keep) or at least 365 days,
  and the change is audited with its old and new values.
- **Scheduled extracts are planned for their own dates,** as every other read between dates has
  been since 2.4.11.
- **Value names no longer claims agent ids name agents.** Since 2.4.11 an agent is known by its
  app identity, so a name given to an agent id reached no page; agents are named in Admin ›
  Reference data.
- **Extracts and several web servers.** A round runs on whichever web server holds the lock, so
  an extract to a local folder was split between the servers' disks while the page said each was
  written. It now fails, saying why, once another server runs the checks, and its result names
  the server.
- **Two `bi` refreshes no longer run at once.** A full rebuild commits a month at a time and
  holds nothing on the fact between months. A refresh that started meanwhile (the nightly run
  during an upgrade's rebuild, say) found its mark, emptied the fact under it, and filled it
  alongside it, so every month after that point was counted twice in `bi`, the rollups and Power
  BI. A second refresh now waits for the first to finish.
- **The rollups follow a full `bi` rebuild.** The dashboard rolled up only the window it was
  asked for, so after a full rebuild finished by the nightly run, or an upgrade whose last step
  was stopped, every older day kept the figures of the old facts for good. Among those figures
  were 2.4.0's Premium rule and the revoke list built on it. The first rollup after a full
  rebuild now covers every day. While a full rebuild has not finished, a dashboard refresh
  leaves the rollups as they are, instead of rolling up a half-written fact and losing the
  months it had not reached.
- **Licenses on renamed and deleted accounts end.** The license history knows a person by the
  sign-in of the time, so an account the directory no longer finds stayed licensed every day to
  today. That made it a reclaim candidate on an account that no longer exists, and after a
  rename the same person was licensed twice. Its licensed days now end with its last use. A user
  the directory finds licensed, whose history leaves nothing held (another Copilot SKU added and
  removed), is now licensed.
- **`-DeleteRows` removes the records altogether.** The purge deleted the records but kept each
  one's shredded row (user, app, thread, time), and the maintenance task kept the flattened row
  too, with the resources and contexts it read (file names, sites, links). They now go with the
  record. `bi` and the rollups keep theirs until `RebuildBi`.
- **A database in another collation works.** The flatten, the license shred and the `bi` refresh
  failed at once with a collation conflict on a database whose collation differs from the
  server's, such as one a DBA created or restored elsewhere.
- **An interrupted read of agent names reads its last batch again.** Stopped in a batch's
  catalog step, the read kept the records' names but not their agents, and the next run skipped
  them, so those agents kept the name read from their id.
- **Compliance counts interactions.** The label and site charts, the Access page's
  labeled-interaction and times-blocked columns, and the label alert counted each resource read.
  An answer drawn from six files with one label counted six, against one in the page's own count
  of labeled interactions. Rebuild the rollups once after upgrading (`-Task
  RefreshDashboard`, upgrade step 3).
- **Power BI honors every Organization grant the dashboard does.** A grant to `DOMAIN\name`
  recorded as a user (a person, or a group `GrantRole` could not look up) gave the whole
  organization on the dashboard but only the viewer's own people in Power BI. The nightly
  directory load now records who each such grant is.
- **A full re-flatten no longer blanks purged records.** `usp_FlattenCopilotAudit @RebuildAll =
  1` emptied the tables first, so every record whose JSON had been purged came back blank. It is
  now refused once any record's JSON has been cleared; the default re-flatten keeps them.
- **A refresh that fails after the nightly merge is made up.** A load was marked merged before
  the flattened table, sessions, `bi` and the dashboard were refreshed, and each run refreshed
  from its own load's start only. A failure that lasted past the 48-hour lookback (three nights
  of *different settings*, or one long catch-up load), or a re-run that found nothing new to
  load, left those days out of `bi` and the dashboard for good, security flags included, while
  the pipeline reported success. Each load now records when its refresh finished, and the next
  run refreshes from the earliest load still owed, even with nothing new to load.
- **A CSV import's refresh is never lost.** An import whose refresh failed or was skipped with
  `-SkipPostProcessing` was never refreshed: a second run skipped the merged files, and the
  nightly refreshes only its own days. Running the import again, or the next nightly, now makes
  it up from the import's earliest record. Left out, `-SessionLicenseDatabase` now reads the
  license databases of the last session build; it read none, so a database built with license
  history refused the session build after the merge.
- **A history backfill with failed windows fails the run.** It logged the failed windows and
  exited 0, so `-History` carried on with the range neither complete nor finalized and reported
  the history loaded and built; the nightly run then failed at *License events* every night. It
  now fails, so the pipeline stops at that step; running it again retries only the failed
  windows.
- **Two merges at once no longer store records twice.** The nightly merge and a CSV import each
  looked for records already loaded and then appended the rest with no lock between, so two at
  once (a console run beside the nightly, or an import beside it) could append the same records
  twice, after which every flatten over those days failed. The merges now take turns under one
  lock.
- **Several license databases work with the nightly run.** The session build compared the
  license list as text, so the same databases in another order or spacing were *different
  settings*, and the nightly could pass only one database: a database built with several, as the
  installer's example shows, failed every night. The list is compared as a set, and the new
  `SessionLicenseDatabases` setting gives the nightly run the list.
- **The session export's `-Build` no longer stops the nightly run.** It rebuilt the production
  sessions under its own defaults (the User rule, no license history), after which every nightly
  session build was refused. It now builds with the last build's settings and refuses others
  without `-Force`.
- **Sessions build on a database whose collation is not tempdb's.** One temp table took tempdb's
  collation, so every session build failed there with a collation conflict.
- **Daylight-saving changes no longer join, split or reorder sessions.** Prompts were ordered,
  and the 60-minute gap measured, on local clock time: in the repeated autumn hour prompts 110
  minutes apart counted as one session and a later prompt could start it, and in spring a
  10-minute gap split one. Order and gap are now in UTC and the day is still cut in the
  reporting time zone. Only sessions in the hours around a change come out differently; `-Task
  RebuildSessions` applies it to sessions built before.
- **A license taken back is recorded.** The license tool looked up only the people in the audit
  data and today's license holders, so someone who never used Copilot stayed *Licensed* after
  their license was reclaimed, and a leaver stayed *Found*. Everyone recorded as licensed is now
  looked up again each night.
- **A manager without a UPN no longer lifts their people a level.** The AD load reported them to
  the manager above, and levels came from that chart alone, so the people under such a manager
  right below the top were level 2 and saw the whole organization. `OrgDepth` now counts every
  manager above, and the dashboard's levels take the deeper of the two.
- **The Power BI account reads the `bi` views and nothing else.** `-ReportingAccount` was given
  SELECT on the whole `bi` schema, tables included, so privacy mode's pseudonyms could be
  matched to `bi.DimUser`'s names. It now joins the role `CopilotReporting`, which each run
  grants every `bi` view to; give the account to `-ReportingAccount` once more to narrow it.
- **Re-running the dashboard installer keeps the site's settings.** A run without every
  first-run parameter put the app pool back on its own identity, the connection string back to
  `CopilotAudit` without `TrustServerCertificate`, turned Kerberos off and added HTTP on port
  80. What is not given again is now kept, the bindings included.
- **A failed dashboard install no longer leaves the site offline.** `app_offline.htm` was
  removed only by the last step; it is now removed whatever happens, and the certificate,
  `-Tenant` and the settings file are checked before the site goes offline.
- **The job-server setup no longer switches to a certificate no app has.** Any run within 30
  days of expiry made a new certificate and put it in the settings, uploaded nowhere without
  `-RegisterApp`. A new one is now made only with `-RegisterApp`, which uploads it to every
  tenant's app, not the first alone.
- **The app registration is not taken on its name alone.** An app someone else had named
  "Copilot audit pipeline" was given admin consent to the whole audit log. The setup now finds
  the app by the client id in its settings; by name it takes only the one app of that name with
  no secret and no owner but you.
- **One run at a time on a database.** Nothing kept the nightly, a run by hand, the installer
  and the maintenance rebuilds apart, so two could load the same windows twice or rebuild `bi`
  under each other and count interactions twice. Each now holds the database while it works, and
  one started beside another stops at once and changes nothing; two downloads into one window
  table are refused the same way. Disable the nightly task before an upgrade, a rebuild or a
  `-History` load.
- **A window split is written whole.** It was three writes, and a run stopped between them left
  a hole that merge or finalize refused for good. It is now one transaction, and a split an
  earlier version left part way is finished when the load resumes.
- **A page that stalls mid-download no longer hangs the run.** HttpClient's timeout ended with
  the headers, so a connection that went silent was awaited until Task Scheduler stopped the
  task 20 hours later. Each page now has its own time limit, and is fetched again.
- **One tenant that cannot run no longer stops the others.** An unreachable tenant database
  ended the nightly run, and a database with no history yet threw instead of saying to load it.
  That tenant now fails alone and the next one runs.
- **Step 7 loads the license history the nightly run reads.** DEPLOYMENT step 7 named four
  license operations, where the pipeline loads eighteen, and the loader refuses to mix them, so
  following it left Agents › Build and publish without history.
- **The upgrade upgrades every tenant.** The guides ran the installer once, which upgrades the
  first tenant's databases alone, and nothing upgraded the others, whose nightly runs went on
  with the procedures they had. They now loop over every tenant in the settings, and read each
  one's license databases as the nightly run does: a tenant without its own `LicenseDatabase` or
  `SessionLicenseDatabases` takes the top-level one, and a blank license database is skipped
  (`-SkipLicenseDatabase`).
- **The Power BI role covers every table a member can read.** The Organization role filtered
  only Users, so Sites, Agents, the organization's security figures and the standalone tables
  were readable whole by every member. Each now follows the role, a viewer who sees everyone is
  marked in `bi.OrgSecurity`, and a Departments role serves department figures alone.
- **`generate_model.py` no longer overwrites a model someone has worked on.** It deleted the
  report pages and every change saved in the project, and the guides named it as the upgrade
  step. It now writes only a project it wrote itself, and the guides say how to take a release's
  model into one you have changed.
- **Licensed users and adoption in Power BI take one period end for every row.** Each group took
  the end of the period that was its own last date, so anyone whose license was removed
  mid-period still counted as licensed.
- **The model carries its refresh policy.** Incremental refresh shipped as a fixed 2025 to 2027
  window with no policy, so history rewritten in SQL never reached the archived partitions. The
  policy is in the model, and the guides say when a full refresh is needed (a rebuild, or an
  app's category changed).
- **A catch-up run is followed by a full refresh of the model.** The model refreshes the last 4
  days, so a night that caught up two or more missed nights (a load refreshes from 48 hours
  before where the data ended), or made up an owed refresh from further back, rewrote days that
  never reached Power BI. The guides now say to refresh the model in full after such a run, and
  the installer says so where its agent-id rebuild rewrote every day; it said "once".
- **What a full refresh is, said once.** *Refresh now* and the scheduled refresh apply the
  refresh policy, so a full refresh asked for by the guides and done that way reloaded 4 days
  only. DEPLOYMENT step 16 now says how: a
  refresh with `applyRefreshPolicy` false on Premium, Premium Per User or Fabric, or the model
  published again on Pro; the other guides point there.
- **The upgrade publishes your own model.** Upgrade step 5 said to publish the model from
  `powerbi\`, which points at `localhost` and has none of your pages or measures. It now takes
  the release's model into your working copy, as DEPLOYMENT and OPERATIONS do, and warns that
  Desktop loads the whole history before it publishes. Step 3 spells out the maintenance
  command, run for each tenant's database, and DEPLOYMENT.md is written for 2.4.12.
- **The release workflow runs with least privilege.** Every job had a write token and actions
  were pinned by movable tags, and a gallery module was bundled with no check. Tokens are
  read-only but for publishing, actions are pinned by commit, and module signatures are checked.
- **The Power BI security test can fail.** It passed on an empty or over-wide result, and its
  manager saw everyone. It now uses a manager below the top two levels with exact counts, and
  the model is checked in CI.
- **Stale statements corrected:** days are cut in the reporting time zone set at install, not
  Eastern time at the top of the finalize script, and `bi.OrgSecurity` does resolve group
  grants.
- **Admin › Value names, Directory and the guides** say what the dashboard does now;
  DASHBOARD.md's table of API endpoints names the roles they need.
- **A part of the organization is sized by the people still in it.** The check on a requested
  part and the "Look inside a team" list counted disabled accounts, so a part of three people
  and several leavers was shown on its own. Both now count only enabled people, as every other
  minimum does.
- **Agent people counts stay above the minimum on charts too.** The per-agent trend, "People
  using the top agents", Agent detail's "People using it" and its By department chart drew
  counts of one or two people, including a "Smaller departments" bar that was itself under the
  minimum. Each point under the minimum is now a gap, and a combined row under it is left out.
- **The board pack's risk signals follow the roles.** Jailbreak, injection and blocked totals
  were shown to every viewer, and labeled content too. They now need the Security role and the
  Compliance role respectively, as on the data API.
- **Adoption is shown only where license holders reach the minimum.** The All departments and
  Organization units tables, the job title, job family, country and office tables, Workforce's
  adoption figures and its By level chart showed a rate for one or two license holders, and so
  did an adoption chart's combined bar when everything was small, and the digest's unit table.
  These are now blank or left out below the minimum.
- **The leaderboard compares only like with like.** "Change (points)" and "Most improved" set a
  group against the period before even when it was then under the minimum. Now they compare only
  when it met the minimum in both periods.
- **People without a job family are not counted when they are folded.** The KPI showed the count
  that the "Smaller groups" fold was hiding. It now shows only when "(no family)" is a row of
  its own.
- **An administrator without the role cannot add or resume a digest.** Only Send now and Preview
  were checked, so a Security digest could be added and resumed without the Security role.
  Adding and resuming are now refused the same way.
- **Manager digests skip parts too small to report on.** Each was refused, marked failed,
  retried three times and reported as "not sent (see Admin > Email)". Such managers are now left
  out, and a refusal is settled as skipped.
- **A digest for someone who has left the directory is refused.** It went out as "(nobody)" with
  zeros and was reported as sent. It is now not sent, with the reason given.
- **Department figures no longer show whether one person used Copilot.** `bi.DepartmentWeek` had
  a row only where someone was active, so a hidden row for a one-person department showed
  whether that person used Copilot that week. Now every department has a row for every week of
  the data, departments smaller than the minimum are combined as *(smaller departments)*, and a
  week with fewer active people than the minimum is blank.
- **The audit log is kept at least a year, whatever is stored.** Only the admin form enforced
  the 365-day floor, so a shorter value set in SQL deleted the log sooner. The nightly retention
  now treats 1 to 364 days as 365.
- **Reporting accounts can read the dashboard's `bi` views.** The installer granted
  `CopilotReporting` only the views that existed when it ran, so `OrgSecurity`, `DepartmentWeek`
  and the other views the dashboard installer creates later were unreadable.
  `Create-CopilotOperationsSchema.sql` now grants every `bi` view to the role.
- **The job server installer passes the license databases the nightly uses.** A saved blank
  `LicenseDatabase` made `Install-CopilotAudit.ps1` run `CREATE DATABASE []` and fail, and
  `SessionLicenseDatabases` was not passed at all, so every nightly then refused the build's
  different settings. Now a blank value skips the license database, and the list is passed as
  `-LicenseEventDatabases`.
- **Loads and CSV imports run by hand wait their turn.** `Invoke-CopilotAuditBackfill.ps1` and
  `Import-CopilotAuditCsv.ps1` took no run lock, so they could load beside the nightly and two
  imports could empty each other's stage, and the dashboard installer's `-GrantDatabaseAccess`
  rebuild could run beside the nightly. All three now take the lock and stop at once, unchanged,
  when another run holds it.
- **Reading agent ids resumes where it stopped.** `usp_BackfillAgentNames @Others = 1` started
  from the first record each time and re-read records flattened since 2.4.11 that were already
  right, so an install stopped after hours began again from zero. Now it saves its position with
  each batch, carries on from it, and skips records flattened since 2.4.11.
- **A session no longer ends before it starts.** In the hour clocks go back, a session's local
  end could read earlier than its local start. The end now never reads earlier than the start,
  and its length is still measured in UTC.
### Changed
- **Admin › Access removes a role with a small × box.** Each role in the grants list had a
  *Remove* button; it is now a small × box beside the role, with room after it, that asks before
  it removes the role.
- **The SID is checked whichever way a sign-in is matched.** An answer from Active Directory, or a
  sign-in name that is a UPN, made the account any person with no SID on record: a manager outside
  the directory table, or an administrator granted by UPN who is not in it. In another domain or
  forest an account can carry anyone's UPN. Such an answer now makes the account a person only
  when the directory records that person's SID and it is the account's. Admin › Directory quality
  › *No SID recorded* lists who this leaves out, placeholder managers included: load them with
  their SID, or map their accounts in `Insights:IdentityMap`; grant roles to accounts outside the
  directory as `DOMAIN\name` or through a group.

### Known limits
- **Microsoft 365 E7's SKU part number is assumed** (`Microsoft_365_E7`, `M365_E7`, `SPE_E7`, each with anything
  after it): no tenant with E7 was tried. Check License pool and set the license lookup's `-CopilotSuiteSku` and
  Admin's *Suites* to the name you see. The suite prices are Microsoft's list prices for July 2026 as published:
  put in your agreement's.
- **A suite move rests on Copilot and Power BI use only**: Defender, Purview, Entra ID P2, Teams Phone, Agent 365
  and the Entra Suite are not in the data, so a move off E5 or E7 is a review, never a saving counted on the page.- A person whose sign-in name changes can count as two users for a few days, until the
  directory load records the new name.
- The dashboard's labeled-content alert can count one interaction twice when it carries two
  labels that both rank high.
- Each web server keeps its own page cache, so two servers can show figures a few minutes apart;
  use sticky sessions (DASHBOARD.md, *Several web servers*).
- Page totals that once fell to 0 are fixed on the pages they did; a wider rework of how pages
  total is left for a later release.
- An administrator's change is made before its audit row is written, so if writing the row
  fails, the change stands without one.
- Admin › Directory quality › *No SID recorded* on 2.4.11 does not list managers outside the
  directory, so the check before upgrading (step 1) can miss them; on 2.4.12 it lists them.

## [2.4.11] - 2026-10-02

Agents under their own names, and page speed at three times the size. An agent now shows the
friendly name the audit log gives it, and stays one agent when its maker renames it. Measured
as the head of an organization of 210,000 people with 120 million interactions, every page
loads in under 1.5 seconds once built ahead, building ahead takes 14 minutes instead of 37,
and 200 people clicking at once are served without an error
([the figures](docs/DEPLOYMENT.md#120-million-interactions-the-2411-test)).

To upgrade: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once, install the
dashboard package over 2.4.10, and refresh the Power BI model once. The installer reads the
agents' names from the records already loaded, in minutes, without flattening anything again.
One new table (`audit.AgentCatalog`) and one new column (`bi.DimAgent.NamedInAudit`). No
figure changes; agents change name, never count.

### Added
- **Agents show the friendly name the audit log gives them.** A Copilot interaction record
  carries its agent's id and readable name (`AgentId`, `AgentName`) at the top of the record.
  The flatten looked for them inside `CopilotEventData`, where no record has them, so every
  agent appeared under a name cut from its identity: a Copilot Studio agent under its schema
  name, and a declarative agent (built in Agent Builder or Copilot Studio) under the last
  twelve characters of an id. Both fields are read now, from either place. A new table,
  `audit.AgentCatalog`, keeps for every agent the log names the name its latest record gave
  it, and `bi.usp_NameAgents` names `bi.DimAgent` from it at the end of every refresh. The
  dashboard, the digests, the new-agent alert and the Power BI model all show that name. A
  name an administrator gave in Admin › Reference data still shows instead of it.
- **A renamed agent stays one agent.** An agent is its id; its name is a label on the id. The
  night the first record under a new name arrives, the same agent is relabeled, in every
  period, and nothing is split or rebuilt. The catalog takes a name only from a record at
  least as recent as the one it has, so records that arrive late or out of order never undo
  a rename. `bi.DimAgent.NamedInAudit` (and `bi.Agents`, and the model) says whether a name
  is the log's own or one read from the id.
- **Records already loaded get their names without a re-flatten.** On the upgrade,
  `Install-CopilotAudit.ps1` runs `audit.usp_BackfillAgentNames` once: it reads `AgentId` and
  `AgentName` from the stored JSON of the records of agents only, writes them to
  `audit.RawLogFlattened`, fills the catalog and names the agents in `bi`. It takes minutes
  where flattening every record again takes hours, and leaves a mark so it is not done twice.
  A record whose JSON was purged keeps what it has; its agent is still named from its others.

### Changed
- **An agent is the one `AppIdentity` names.** Some records of an agent carry an `AgentId` and
  others of the same agent do not (seen on two live tenants), so keying on `AgentId` first, as
  the rule read, would have split one agent in two the day the flatten began to read it. The
  agent is the one `AppIdentity` names (`Copilot.Studio.<...>`, `MicrosoftAgent.<...>`), and
  `AgentId` only where `AppIdentity` names none. No real record was keyed the other way, so no
  agent changes key. The rule is in one place, `bi.fnAgentIdentity`.
- **The name read from an id, where the log gives none.** A declarative agent shows everything
  after `Copilot.Studio.` (`Declarative.T_<id>`), not the last twelve characters of the id. One
  of Microsoft's shows Microsoft's own name for it, the part after `MicrosoftAgent.`
  (`OutlookDraftsChatSteering`), not the internal name that follows.
- **Pages that read a list edited through the day are kept, too.** Flagged interactions, the
  three non-human account pages and the board pack read lists people change all day (triage,
  confirmations, exported license actions), so they were never kept and ran their queries on
  every visit: 0.4 to 1.2 seconds alone, and the first pages to queue under load. Each list
  now has a version of its own, read from the database for every page that shows it; a page is
  kept under it, and an edit, made on this web server or another, shows on the very next page.
  With 100 people clicking at once on whole-organization pages: 194 requests a second with a
  median of 5 ms and none failed, from 63 a second with a median of 152 ms, one in a hundred
  over 20 seconds, and two failed.
- **Retention and habit** counts in the database. The page read every person-week (2.5
  million rows at 210,000 people) and looped over them, 3 seconds on every visit, kept or
  not. It now reads how many people share each pattern of weeks: 2 seconds the first time,
  0.1 after.
- **Copilot on non-human accounts** (Licensing, Security and Compliance) works the rules out
  once a visit, not four times, compares names as plain lowercase text, and looks up the last
  day of use only for the rows it shows: 0.4 seconds, from 2.5. The alert, the board pack and
  the removal files use the same query and gain the same.
- **Security › Flagged interactions** picks its 50 rows before joining them to people, apps
  and agents when it is sorted by something the flag itself holds, as it opens: 0.8 to 1.2
  seconds for a year, from 1.5 to 1.9.
- **Admin › Reference data** reads the labels' totals in one pass and keeps them until the
  data changes: 1.5 seconds the first time and 0.02 after, from 2.7 every time.

### Fixed
- **A report could run with a query plan built for other dates.** SQL Server plans a query for
  the values of whoever runs it first and reuses the plan for everyone after. The same report
  query runs for a week and for a year, for the period and for the one before it; the period
  before a year of data is empty, and a plan built for that was then used for the year itself.
  At 120 million interactions the trend behind most pages took 77 seconds that way and timed
  out at 180 days, so ten pages failed with an error at that period and building the pages
  ahead took 37 minutes. Every read between dates now says how it wants to be planned: for a
  typical range across the whole organization, and afresh inside a manager's part of it (ten
  people or seventy thousand). The same query takes 4 to 6 seconds, the ten pages load, and
  building ahead takes 14 minutes. A plan changes how a query runs, never what it returns.
  It can happen at any size: the larger the data, the worse the wrong plan.
- **A page inside one manager's part could take two minutes and fail.** To plan a query inside
  a manager's part of the organization SQL Server has to guess how many people that is, from a
  sample of the org chart, and for some managers it guessed one. Planned for one person, the
  query read the facts again for each person really there: for a team of 584 at 120 million
  interactions, Leadership › Value and the board pack ran for two minutes and failed, every
  time, while the same pages for the team beside it took a second. The people in scope are now
  listed first, in a temporary table, and every query reads that list: counted, not guessed.
  Both pages load in 2 seconds for that team, and every page for it in 24 seconds in all.
  Found by the load test: it was the only error left at 50 and 100 people at once, and with
  it fixed no request failed at any size of crowd.
- **The CSV of Upgrade, train or revoke failed for a long list.** The people on the list were
  sent to SQL Server as one parameter each, twice, and the server takes 2,100: a page of 50
  was fine, and the download failed past about 1,050 people. They go as one list now.
- **`powerbi/generate_model.py` dropped the file types.** `FileTypes` was added to the model by
  hand in 2.4.6 and not to the generator, so running it removed the table and its
  relationship. It writes them now, with the tags they shipped with.
- **The example for naming an agent from the command line** (`-Task NameAgent`) passed the
  schema name as `-AgentId`; the task takes the agent's id, which is its `AppIdentity`.

## [2.4.10] - 2026-10-02

Clearer names, less clutter, and times in your own time zone. Nothing to rebuild: replace the
scripts, run `Install-CopilotAudit.ps1 -Dashboard` once, and install the dashboard package
over 2.4.9. No table changes, and an existing database keeps the time zone its days were cut in.

### Added
- **A time zone setting, the server's by default.** Admin › Access › Settings has a *Time
  zone*. Every time the dashboard shows is in it, and each column says which: *When (Eastern
  Time)*, not *When (UTC)*, on the audit log, pipeline runs, license reads, alerts, digests,
  extracts and training imports, in their CSV files, in the stale-data banner and in the
  pipeline and freshness alerts. Digests, alerts and extracts go out by its clock. Left on
  *Default* it is the zone the data's days are cut in; with none, the web server's own.
- **A new install cuts its days in the server's time zone.** With no `-ReportingTimeZone`,
  `Install-CopilotAudit.ps1` gave every database Eastern time, whatever the server. A database
  with no records yet now takes the installing server's own zone. A database that holds
  records keeps its zone: its days are already cut, and that cannot be changed.
- **On to the next report.** The foot of every report offers the one before it in its section
  and the one after, each with what it answers, and keeps the period and the part of the
  organization being looked at. Only reports the person can open are offered. By the end of a
  report the list of reports is a long way up, and on a phone it is folded away.
- **A wrong address gets an answer.** An address with no page behind it (mistyped, or a
  bookmark to a page since moved) returned nothing, which a browser shows as a blank page. It
  now gets *Page not found*, with the address, the reports nearest to it among those the
  person can open, and the way to the start page. The answer is still a 404; the data API and
  files are answered as before.

### Changed
- **No Period box on a report it does not change.** Reports with a window of their own
  (today's licenses, the last 30 or 90 days, all history) showed the Period box although
  choosing a period changed nothing on them. The box is left out there, and the bar says what
  the report covers ("Covers today's licenses"). The period chosen elsewhere is kept.
- **Report names that say what the report is.** *Inventory* was two reports and is now
  *License inventory* and *Agent inventory*; *Agents* (a report in the Agents section) is
  *Agents in use*; *People* (a report in Enablement, beside the People section) is *People by
  engagement*; *Signals* and *Signals by unit* are *Security signals* and *Security signals by
  unit*; *Demand* is *Demand for licenses*; *Resource access* is *Access to labeled content*;
  *Controls* is *Copilot controls*; *License cohorts* is *Retention by license month*. The
  name in the list is the title on the page (Admin › Access was titled *Access and roles*).
  Addresses are unchanged, so links and bookmarks still work.
- **Four more reports say what they cover.** Retention and habit (the last 12 complete weeks),
  Retention by license month (licenses that began in the last 12 months), Not started (today's
  licenses) and License optimization (the last 30 days and the 13-week forecast) ignored the
  period too, and now say so in place of the Period box. Every report was checked at 30 and at
  365 days for this.

- **Plain words.** *Multi-turn sessions* is *Sessions with a follow-up* everywhere (the share
  of sessions where the person replied to Copilot at least once), and *Multi-turn users* is
  *People who followed up*. "In scope" is gone: figures are "of 2,274 people in the
  organization", or "in this part of the organization" for a manager. "Aggregates only" is
  "Totals only: no one is named". Counts read as a sentence: "1 unit is combined", "3 units
  are combined", not "1 unit(s) are combined".

- **Leadership reports say Premium license where they mean it.** On Overview the chart's lines
  are *Premium license holders*, *Used Copilot, with a license* and *Free Copilot Chat only*
  (they were *Licensed*, *Active, licensed*, *Copilot Chat only*), and *Adoption by
  organization* is *Adoption in each part of the organization*. The Interactions chart says
  what an interaction is. On Scorecard each *Change* column names what changed (*Premium
  change*, *Free-only change*, *Active change*, *Interactions change*). *Worth* is *Estimated
  value* and *Against the license cost* / *Return* is *Return on license cost*, the same on
  Value and time saved and the Board pack. On Use cases, *With an agent* is *Interactions
  through an agent*.

- **Adoption reports use the same names as Leadership.** On Funnel and trend, *Licensed today*
  is *Premium licenses today* and *Active in the period* is *Adoption* (it is the same figure
  as Overview's); the funnel's bars say who each one counts (*License holders who used it in
  the period*, *Anyone using Copilot in the last 7 days*). Retention by license month no longer
  says "cohort". On Targets the second *Target* column, the value aimed for, is *Goal*. On
  Drops and spikes, *Kind* is *Drop or spike*. Under each title, the audience reads as people:
  *For Copilot program leads*, *For Copilot Studio makers and the center of excellence*.

- **Licensing reports in plain words.** *Licenses by SKU* is *Licenses by product (SKU)*, with
  what a SKU is; *Licensed but not active in the period* is *License holders who did not use
  Copilot*; *License the audit record reports* (and *License the records report* on Upgrade,
  train or revoke) is *License type Copilot recorded*, explained without field names; on Use
  ranking the *Free* and *Premium* columns say they count interactions, and its note gives
  the 2.4.8 rule for Premium; *Read (UTC)* is *Last read (UTC)*; on Departures ahead *From* is
  *Date from*. Overlapping licenses, before its data has loaded, says what is missing and when
  it fills, not which release brought it.

- **Security and Compliance say what their words mean.** Security signals explains a
  jailbreak, a prompt injection and a blocked resource in a sentence each. "In the reporting
  time zone" names the zone ("in Eastern Time") on the five reports that show an hour of the
  day. "One level down" is "each part of the organization one level below". On Oversharing
  hotspots the columns are *A person's OneDrive*, *People who reached it*, *Times read*,
  *Share labeled*, *Times blocked* (they were *OneDrive*, *People*, *Reads*, *Labeled*,
  *Blocked*); on Access to labeled content, *Days with one*, *Sites reached*, *Times blocked*.

- **Agents and Enablement.** An agent's *Source* is *Built in*, as Agent inventory calls it.
  Agents costing credits had two columns named *Without a license*: they are *Interactions
  without a license* and *People without a license*. Training effect had two named *After*:
  each column now says whose it is (*Attendees before*, *Attendees after*, *Colleagues before*, *Colleagues after*). On Champions the
  rank column has a heading, and *Back-and-forth conversations* is *Sessions with a
  follow-up*, the name the other reports use. Agent hand-offs and Messages per prompt explain
  themselves without a field name or a release number.

- **Forecasting in plain words.** The forecast explains its method and its shaded band in a
  sentence ("where the figure should fall 19 times in 20") before naming the statistics. Its
  lines are *License holders*, *Used Copilot* and *Free Copilot Chat only*, as on the other
  reports. License optimization's columns say they count licenses, and its note defines
  *Unused*, *Light users* and *Heavy demand*. *A month (USD)* is *Cost a month*, *Added cost a
  month* or *Cost change a month*, whichever it is; on License action outcomes *What* and *By*
  are *Action* and *Exported by*.
- **Governance without "grounding".** *Models and grounding* is *Models and web search*; *Web
  grounding* and *Web grounded* are *Interactions that searched the web* and *Searched the
  web*; *Agent sprawl* is *Every agent seen, by where it was built*, with what sprawl looks
  like in its note; the deferred data-loss check says what the mark is and who sets it.
- **Admin › Access explains each setting on its own line,** under the form, instead of in one
  paragraph for all of them.
- **A refused page says who to ask and where to go.** "An administrator can grant it" named
  no one. A page you may not open now lists up to three of the dashboard's administrators by
  name (people granted Admin directly; none in privacy mode) and links to the start page.
- **The start page says how current the data is, and what a role is for.** Under *Your
  access*: "The reports hold Copilot use up to 26 Sep 2026, and were last refreshed 2026-10-01
  16:49 Eastern Time", and what holding a role (or none) means for the reports listed. Its
  introduction says how to find a report, not where the data comes from.
- **Find a report finds more, from the keyboard.** A section's name or its audience brings
  all its reports ("licensing", "finance"); the box says how many matched; the down and up
  arrows walk the matches and Enter opens one; pressing / anywhere on a page puts the cursor
  in the box. With no match it suggests what to type.
- **The filter bar says what the names in it are.** The path down the organization starts
  with *Showing*, and the part being shown says how many people it covers ("Alex Saleh and 54
  people under them"); the teams in *Look inside a team* say "people" after their count.
- **One set of column names in the comparison tables.** The tables that compare departments,
  units, countries, offices, job titles, job families and tenants called the same two things
  *Licensed* and *Active*. They are *License holders* and *Used Copilot* everywhere (and
  *Share licensed* is *Share with a license*), matching the charts above them. On Use ranking
  the Yes/No column is *Has a license*. The same names head the CSV files.
- **Charts are readable on a phone.** A chart was drawn for a wide screen and shrunk to fit, so
  on a phone its text was a few pixels high. On a narrow screen every chart is now drawn for
  that width: its text is about 10 pixels, a line's end carries its value alone (the names
  are in the legend above it), a bar's name wraps onto as many as five lines, and a heatmap
  labels fewer columns. The browser tells the server the screen is narrow with a cookie that
  holds nothing else, and fetches the page once more when that changes. Six label problems
  remain at phone width, on four reports with long site addresses or their own charts.
- **A long name beside the first bar stays inside its chart.** A name of three lines or more
  (a site address, on a phone most names) rose above the top of the chart on the first row and
  lost the top of its first line. The first row now has the room.
- **Usage by license reads on a phone.** Its two charts were still drawn wide and shrunk; they
  are drawn at the narrow size like the rest.
- **On a phone the headline figures sit two to a row.** They were stacked one under another,
  so a report with five of them opened with three screens of figures before its first chart.
- **An information icon stays with its label.** Where a title or a figure's label wrapped, the
  icon could land on a line by itself. It now goes with the label's last word.
- **Admin › Health answers first.** It listed the steps and left the reader to work out
  whether the data was current. Three figures now open the page: the day the reports show data
  up to, whether the last pipeline run succeeded (and where it stopped if not), and how many
  steps are behind, by name. The steps have names that say what they are (*Report tables*,
  *Dashboard totals*, *People directory*) with a line on what each does, a way of loading
  records that a site never uses reads *Not used* instead of a warning, and the page follows
  the *Data is stale after* setting instead of a fixed 36 hours.
- **Admin forms are tidier.** A checkbox sat on a line of its own above its words; it now sits
  before them. A button's words no longer break onto two lines, a digest's actions sit side
  by side, and on Admin › Email the *Exchange Online* and *SMTP server* headings and their
  notes sit above their fields instead of beside whichever field came next. Adding a target
  offers the measures by the names the reports use (*Share of people active*, not
  *ActiveShare*), and the list of digests no longer says each name twice. On Admin ›
  Classifications a rule's pattern is called a pattern, not "Job title like".
- **Agent detail and App detail say what to do.** With nothing chosen the page said "Choose an
  agent above" over a box that was below it. The box is now headed *Choose an agent* (or *an
  app*), is drawn like the dashboard's other boxes, and links to the report where one can be
  picked by name. Messages that said "in your scope" say "among the people you can see", and
  the Leaderboard by country or company no longer counts "countrys" and "companys".
- **"Not set up yet" messages are written for the reader.** A report whose data is not there
  yet said so in installer's terms ("arrive with 2.3.0's operations schema", "not in the
  rollups yet"). Each now says what is missing in plain words, then what an administrator
  does about it.
- **Easier with a keyboard or a screen reader.** The first press of Tab on any page offers
  *Skip to the page*, past the list of reports; before, the report was a hundred links away.
  Every table's column headings are marked as such, so a screen reader reads each figure
  with its column's name.
- **A wide table shows that it continues.** A table wider than its panel scrolls sideways, and
  on a phone its last columns were simply cut off at the edge. A soft shadow now marks the
  edge a table continues past, and goes when that end is reached.
- **The error page says what to do.** *Something went wrong* now says to try again, names
  the page that failed and the time to give an administrator (which is how the error is found
  in the site's log), and links to the start page. The error itself is still never shown.
- **A heat map's cells say what their figure counts.** Resting on a cell showed "Wed, 14: 20".
  It now reads "Wed, 14:00 to 14:59: 20 interactions", and likewise on the other six heat
  maps: the share of a unit's people who used Copilot, signals per 1,000 interactions, the
  share of interactions that touched labeled content, a month's license holders week by week.
- **On a phone the report comes first.** On a narrow window the list of reports sits above the
  page and filled the first screen. It now folds behind one button that says where you are
  ("Leadership › Overview"); *Find a report* stays in view. The time zone box no longer runs
  off a narrow screen.
- **Long column headings wrap instead of making the table scroll sideways.** A heading now
  breaks onto a second line between words, so wide tables (Scorecard, Use ranking, Agents
  costing credits, Training effect) show more of their columns at once; a figure with its
  arrow or unit stays on one line.

### Fixed
- **An old link to someone's organization showed zeros under "Whole organization".** A link
  with a manager who is no longer in the directory (`?org=` with a sign-in nobody has) opened
  a report that said *Whole organization* and showed nothing. A page now shows the whole
  organization and says why. Someone who sees only their own part, following a link to a part
  that is not theirs, got their own part with no word of it; the page now says so, in the
  same words whether or not such a person exists. The data API and the digests are unchanged:
  they keep to what was asked for.
- **The audit log counted data API calls as admin changes.** Admin › Audit log showed two
  figures named *Admin changes*; the second was the data API's calls. Each kind now has its
  own name (*Page views*, *Refused*, *Exports*, *Data API calls*, *Admin changes*), used by
  the figures, the filter and the Kind column alike; the download keeps the words the log
  stores (View, Denied, Export, Api, Admin). "by 1 people" is "by 1 person".
- **Pointers to a page that does not exist.** Five places sent the reader to *Admin >
  Settings* for the pay-as-you-go price, and the license export script to *Admin > License
  pool*. The price is set in Admin > Access, and the pool is Licensing > License pool.
- **Date labels ran into each other on the Forecast charts** with a 52-week forecast (a year of
  history and a year ahead in one chart). A chart now draws fewer date labels when they would
  not fit beside each other.
- **The license cost of a period was two amounts.** Value and time saved took a month for 30.4
  days and the Board pack for 30, so 1,269 licenses over 30 days cost 37,569 on one and 38,070
  on the other. Both now take a month for a twelfth of a year (37,548 for that example; a full
  year is exactly twelve months' cost).
- **"For copilot program lead".** The line under a report's title lowercased the first word
  of its audience whatever it was: *For copilot program lead*, *For hR and people analytics*,
  *For aI governance and architecture*. Names and abbreviations keep their capitals.
- **License optimization drew departments in a different order from one visit to the next**
  when two had the same gap between unused licenses and demand. Ties are now in name order.

## [2.4.9] - 2026-10-02

Adoption no longer dips at weekends, an administrator can turn any report off, and a rebuild
that was stopped part way finishes itself.

Install over 2.4.8: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once, and
reinstall the dashboard from its package. If the reporting tables hold fewer interactions than
were flattened, the installer rebuilds them in full, with every day of the rollups.

### Added
- **Admin › Reports shown: turn any report off.** Every report is listed by section, laid out
  as the start page is, each with a box to tick; a section's own box ticks or clears all of it.
  A report that is off is gone for everyone, administrators too: from the navigation, from the
  start page, and at its address (404), with its exports and forms. Ticking it brings it back;
  nothing is deleted. Roles and levels still apply to the reports that are on, and Admin pages
  cannot be turned off. Digests, extracts, the board pack and the data API are not changed by
  it. Kept in `dash.Setting` (one row a report), so there is no schema change.

- **The navigation is short, and says what each report is.** The list on the left was every
  report at once, three screens long. Sections now fold, with the one you are in open:
  selecting a section opens its reports under it or folds them, and moves nothing else in the
  list. The list stays on screen while a report scrolls. *About these reports*, under an
  open section, opens a panel of its reports under headings (Licensing: inventory and pool,
  cost savings, policy breaches, changes ahead), each with a sentence on what it answers.
  *Find a report* narrows the list as you type, by name or by what a report answers. Resting
  on a link, or reaching it by keyboard, shows that sentence beside the list.
- **Your most used.** The first section of the list, and the first card of the start page:
  up to ten reports the person opened most in the last 90 days, once they have opened three.
  Counted from the page views already in the audit log, once a day; nothing is saved for it
  and no table is added. A report they can no longer open, or one turned off, is left out. The start page is the full index, with the same headings and sentences. Licensing,
  Adoption and Leadership list their reports in the order of their headings.

### Fixed
- **The adoption rate on Leadership › Overview fell every weekend.** It showed the share of
  license holders active on each day, which is use, not adoption. It is now, at each point, the
  share of the people holding a Premium license who used Copilot in the 28 days up to it: a
  rolling four weeks, so weekends and holidays do not move it. How many used it each day stays
  in *People using Copilot*, beside it. The first 28 days of the data read low.
- **A full rebuild of the reporting tables that was stopped part way left months missing, and
  nothing noticed.** The rebuild empties `bi.FactInteraction` and fills it month by month; an
  interrupted run left the later months out, the installer saw nothing to do, and the nightly
  refresh added new days after the gap. `bi.usp_RefreshBi` now leaves a mark
  (`bi.RebuildInProgress`) while a full rebuild runs, and any refresh that finds it rebuilds in
  full. The installer also rebuilds, with every day of the rollups, when the mark is there or
  when the fact holds fewer than 99 in 100 of the flattened records (a rebuild cut short before
  2.4.9).

### Changed
- **Leadership › Overview names the license.** The adoption chart is titled *Adoption rate:
  Premium license holders* and its note starts with it; *Licensed today* is *Premium licenses
  today*.

## [2.4.8] - 2026-10-01

Licensed use is read from what Microsoft writes into each record instead of being inferred, and
"licensed since" is filled.

Install over 2.4.7: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once (it
rebuilds the reporting tables and every day of the rollups, once, which takes as long as a full
refresh), run `tools\Update-CopilotAuditEnrichment.ps1 -AllLicensedUsers` once to fill the dates,
and reinstall the dashboard from its package.

### Fixed
- **A license used for Copilot Chat in work mode could be listed for revocation as "used only web
  Copilot Chat".** Premium use in chat was inferred: the record listed a resource and did not
  search the web. That was wrong three ways. A chat that read work files and also searched the
  web counted as free. A work-mode chat that read nothing counted as free. And the web pages a web
  search cites are themselves listed as resources, so the test did not separate web from work.
  The rule now reads the record's app identity: `Copilot.M365Copilot.Bizchat` (work mode) and
  `Copilot.M365Copilot.Apps` (inside an app) are licensed use, `Copilot.M365Copilot.WebChat` is
  not unless it read work content, and `Copilot.Studio.*` agents are not. Work content is a
  resource in SharePoint or OneDrive, Outlook or Teams, or a mail, a Teams message, a meeting or a
  connector item. A record without one of these identities is decided by its app's category and
  work content, as before. `bi.FactInteraction.UseKind` keeps the answer for each interaction.
  Web Copilot Chat opened inside Teams or Outlook, which counted as Premium, no longer does.
- **Use before the "licensed since" date counted as unlicensed.** Entra's date is when the
  current assignment began, which a reassignment moves forward. A record Copilot itself marked
  Premium now counts as licensed at the time, whatever the dates say.
- **"Licensed since" was empty.** The license tool looked for the word Copilot in the name of the
  service behind each of a person's plans, which most Copilot plans' services do not contain. It
  now matches the Copilot SKU's own service plans by id (those no other SKU in the tenant
  carries) and keeps the earliest live assignment. With the date filled, the revoke list's
  "licensed for at least 30 days" rule applies again.

### Changed
- **Upgrade, train or revoke says what it found.** A revocation candidate who used Copilot reads
  "No licensed use in the records: N days in 30 of web Copilot Chat or agents only", and the rule
  above the list names what counts.

## [2.4.7] - 2026-10-01

Every page loads in under 2 seconds for a year, measured as the head of an organization of
70,000 people with 40 million interactions; and Forecasting › License optimization, which
2.4.6 broke, builds again.

Install over 2.4.6: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once (it
adds `dash.FlaggedInteraction`, which the next refresh fills), and reinstall the dashboard
from its package. The site builds its reports in the background a few seconds after it
starts; Admin › Health › *Report speed* shows when it has finished.

### Fixed
- **Forecasting › License optimization failed for everyone in 2.4.6** (*Cannot perform an
  aggregate function on an expression containing an aggregate or a subquery*): the protected
  levels are now joined instead of tested inside its counts. The layout audit that should
  have caught it now fails on a page that shows the error page.

### Changed
- **Report pages keep their query results until the data changes, and are built ahead.** The
  data changes at the nightly refresh and when an administrator changes a setting or
  reference data; in between, the same query gives the same rows. Results are kept in memory
  under the tenant, the query's text and every parameter (the scope among them), and
  dropped when the dashboard is refreshed, a pipeline run is recorded, the licenses are read,
  or a setting or reference table changes, here, on another web server or from
  `Invoke-CopilotMaintenance.ps1`, and at midnight UTC. After each change the site builds
  every report for the whole organization at every period in the background (426 page
  views in under 5 minutes at 40 million interactions), so the top two levels and
  Organization holders get every page from memory; a manager's own part of the
  organization is kept from its first view. Who the viewer is and what they may see are
  settled from the database on every request, as before. Admin pages, exports, the data
  API, forms, and lists edited all day (flag triage, exported license actions, confirmed
  accounts) always read the database. `Insights:QueryCacheMinutes` (720; 0 turns it off) and
  `Insights:WarmPages` are in the site's settings; Admin › Health has a *Report speed* panel.
- **Security › Flagged interactions reads a list of the flagged interactions the refresh now
  keeps** (`dash.FlaggedInteraction`), instead of reading their record ids out of the whole
  interaction fact: 4.4 seconds to under one for a year at 40 million. This page is never
  answered from memory, since its triage changes all day.
- **Forecasting's weekly history is read in one pass** instead of once for each of its five
  columns: 4.9 seconds to about one, for Forecast and License optimization.

## [2.4.6] - 2026-10-01

Install over 2.4.5: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once, and
reinstall the dashboard from its package. The installer adds the file type of every
resource Copilot read, and, because the resources already loaded have none, **refreshes
bi in full once**: as long as a full bi refresh takes (2 to 4 hours at 20 million
interactions), with the data readable throughout. It also adds the `ProtectedLevels`
setting (5 until changed). Then refresh the Power BI model once: it gains a FileTypes
table.

### Added
- **Adoption › Usage by license** (Adoption role), one page for licensed, unlicensed or
  everyone in the part of the organization chosen in the filter bar: people, active and
  inactive, as counts and shares; Copilot use by app, and by the file type it read;
  the highest and lowest users; minutes used, by person and by app, with average cards for
  Outlook, Teams and Copilot Chat, and every conversation longer than one prompt in a
  sortable, searchable list with its CSV; interactions by app over the period, with each
  app's lowest, highest and mean point; and people by days active. It shows when the
  database was last updated and the latest audit record it holds. Minutes are the span of
  each conversation from its first prompt to its last, so they are a floor on the time
  spent. Measured at 40 million interactions over a year, each of its queries takes under
  3 seconds and they run side by side.
- **The file type of every resource Copilot read**: docx, xlsx, pptx, csv and so on, taken
  from the resource's name, and for anything that is not a file its kind (a mail, a Teams
  message, a Stream video, a whiteboard, a web search). It is `bi.FactAccessedResource.
  FileTypeKey`, named in the new `bi.DimFileType`, in Power BI's AccessedResources with a
  new FileTypes table, and on Usage by license as *Copilot use by source*.
- **Leaders are never on a revoke or train list.** Levels 1 to 5 of the organization (Admin ›
  Access › *Never on revoke or train lists*, any number from 1 to 15, or none; also
  `Invoke-CopilotMaintenance.ps1 -Task SetDashboardSetting -Name ProtectedLevels`) are left
  out of Upgrade, train or revoke (train and revoke), the Swap list's take side, Unused
  licenses, Better on pay-as-you-go, Fading use, Not started, Enablement's one-off and
  not-started people and License optimization's counts, and so out of their CSVs, the Entra
  bulk files and scripts, the Licensing digest's counts, the Board pack, Budget and renewal,
  and the data API. Each list says which levels it leaves out. Lists of accounts nobody can
  use keep everyone: Licenses on disabled accounts, Departures ahead and Copilot on
  non-human accounts.

### Fixed
- **The data API's `/api/v1/license-actions?kind=train` and `kind=revoke` failed** with
  *Invalid column name 'P'*: they now read the same activity as the page, so they list the
  same people.

## [2.4.5] - 2026-10-01

A Copilot license on an account that is not a person is now reported as a policy breach,
with an alert, removal files and administrator-confirmed exceptions. The Scorecard splits
adoption into Premium and free-only use, every table sorts by its column headers, trend
charts keep event names off the data, adoption rankings no longer rest on one or two
people, and every upload has a mapping file to download.

Install over 2.4.4 (or 2.4.3): replace the scripts, run `Install-CopilotAudit.ps1
-Dashboard` once (it adds `dash.NonHumanException`, the non-human rules' settings, and
the dashboard's read access to `audit.GroupMember`), and reinstall the dashboard from its
package. Then check the rules in Admin › Reference data › *Non-human accounts*: the
built-in ones are on, and your service-account employee types and AD groups are yours to
add. The first check after the install alerts once for every breach it finds.

### Added
- **A Copilot license on a non-human account is a policy breach.** The page that listed
  them for Licensing (*Licenses on non-person accounts*, 2.4.3) is now *Copilot on
  non-human accounts*, in Security and Compliance as well as Licensing, for each role. It
  counts the breaches in red, says why each account was flagged, and has an Entra bulk
  remove file and a PowerShell script to remove every one, recorded for License action
  outcomes. The board pack's risk table counts them.
  - **The rules are yours** (Admin › Reference data › *Non-human accounts*): guests;
    sign-ins and names that read like a service, shared, test or room account; accounts
    with no manager outside the org chart; and, new, sign-in patterns of your own, the
    employee types that are not people, and AD groups of service accounts, whose members
    the nightly directory load now reads.
  - **An alert** goes to the Security and Licensing recipients, the webhook and the event
    log (ID 2002) the first time each account is found, and again if it comes back after
    it was cleared. Account names are left out in privacy mode, where the page is hidden.
  - **An account that is a person after all** is confirmed by an administrator on the
    page, with the reason (`dash.NonHumanException`): it stops being a breach and raises
    no alert, and *Flag it again* undoes it. Both are audited.
- **Leadership › Scorecard splits adoption into Premium and free only**: license holders
  who used what the license pays for (Copilot in Word, Excel, PowerPoint, Outlook or
  Teams, or chat over work content), and those who used only what is free without it.
  The two add up to Adoption; each has its change on the period before, as KPIs and for
  each unit. Units high on free-only adoption are candidates for Licensing › Better on
  pay-as-you-go. Until the rollups are rebuilt with 2.3.0, the page says so and keeps the
  single figure.
- **Every report's tables sort by their column headers.** Click a header to sort by it,
  and again to reverse. Numbers, percentages, money and dates sort by their value, not
  their text; numbers and dates open largest or latest first, text A to Z. A long list of
  people, which comes 50 rows at a time, is sorted in the database, so the order covers
  every page of it and its CSV export, not only the rows on screen. The sort choice beside
  its search box says when a column or a reversed order is in force. Columns of buttons
  don't sort, nor do tables whose order is their meaning, such as a funnel's steps or
  weeks in sequence, and a *Smaller groups* or total row stays at the bottom. The arrow
  beside each header shows the sort, and screen readers announce it.

- **Download the mapping file** beside every upload. Admin › Value names: every value of
  every column with its name and note in one CSV (or one column's from its view), in
  exactly the columns the upload reads. Admin › Training records: every attendance record
  held, as UPN, session and date. Download, edit, and upload it back; values a download
  guarded against spreadsheet formulas (a leading `'`) are read back as they were.

### Changed
- **Adoption rankings rest only on groups with at least the minimum group size of license
  holders** (5 by default): Adoption › Departments, Leadership › Organization and Board
  pack, Regions (countries and offices) and People (job families, employee types,
  managers and individual contributors). A department whose 2 license holders both used
  Copilot showed as 100% and, with many like it, filled the top of the chart. Those groups
  are now one combined bar at the end, ties are broken by the number of license holders,
  and every bar shows its "36 of 40" beside the rate, not only on hover. The Departments
  table lists such departments after the ranked ones.
- **Events on trend charts are numbered badges above the chart, with a key below it.** Their
  names were written inside the plot, over the lines, where they collided with each other
  and, on half-width charts, piled up over the data. The dashed line stays, lighter; events
  in the same week share a badge; hovering a badge shows each event and its kind.
- **Licensing › Overlapping licenses leaves out licenses that cost nothing a user**: the
  Copilot Studio user license (`VIRTUAL_AGENT_USL`, and its GCC and GCC High forms), viral
  sign-ups and trials. Removing one saves nothing, so they are no longer listed as
  overlaps.

### Fixed
- **Information icons' text is no longer covered by the pointer.** It now opens under the
  icon instead of following the pointer, and the icon uses the hand pointer rather than
  the help pointer, whose large question mark sat on top of the text.

## [2.4.4] - 2026-10-01

The dashboard can be limited to the top levels of the organization, set in the dashboard
itself, and the personal features are gone: My Copilot, saved views and the personal
weekly email. No table changes.

Install over 2.4.3: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once
(it adds the `MaxViewerLevel` setting, off until chosen, and removes the personal email's
setting), and reinstall the dashboard from its package. Then choose the levels in
Admin › Access › *Who can open the dashboard*.

### Added
- **Who can open the dashboard** (Admin › Access): *Everyone in the directory*, as
  before, or *Levels 1 to N* below the top of the organization, up to 15, each choice
  showing how many people it lets in. With a limit, everyone else is refused every page,
  CSV export, file download, form and data API call, with a page that names the levels,
  and each refusal is in the audit log; the navigation lists nothing for them. Anyone
  granted a role other than Admin is let in whatever their level, so Admin › Access is
  the list of exceptions. An administrator outside the levels keeps the start page and
  the Admin pages, so a wrong limit, or a wrong top, can always be put right. Manager
  digests go only to managers within the levels. The level comes from the directory
  record of the SID-checked sign-in, never from the request. Also
  `Invoke-CopilotMaintenance.ps1 -Task SetDashboardSetting -Name MaxViewerLevel -Value N`
  (0 for everyone). *Check someone's access* says when the limit keeps a person out.
- **Managers who do not get the digest** (Admin › Alerts and digests): an administrator
  stops, or restores, one manager's digest. Opt-outs made before 2.4.4 are kept.

### Removed
- **My Copilot**: *My use*, *Email* and *Saved views*, with the *Save view* button on
  every report and the saved start page. Links to `/me` in earlier emails open the start
  page. `dash.SavedView` and `dash.DigestPreference` are kept as they are, with their rows.
- **The personal weekly email**, and its switch in Admin › Alerts and digests.

### Fixed
- **Admin › Health moves to `/admin/health`.** It was the only page at the bare
  `/admin`, an address web servers commonly block with a server-wide rule (URL Rewrite
  or Request Filtering matching `^.*/admin/?$`). There it answered IIS's *404.0 - Not
  Found* from *IIS Web Core* while every other Admin page, all below `/admin/…`, worked.
  The menu and the links in the pipeline, stale-data and certificate alerts point at
  the new address, and `/admin` redirects to it where nothing blocks it, so bookmarks
  and earlier alerts still arrive.

## [2.4.3] - 2026-09-30

Eight new pages that each end in an action that saves money, every report saying who
it is for and what to do with it, and a license tool that survives a dropped
connection. Measured on 70,000 people and 40 million interactions as the head of the
organization, each new page loads in under 2.5 seconds for a year.

Install over 2.4.2: replace the scripts, run `Install-CopilotAudit.ps1 -Dashboard` once
(it adds `audit.UserLicenseSku`, two leave-date columns, and the dashboard's read access
to the new table), and reinstall the dashboard from its package. No data is reloaded.
The next license tool run fills the SKUs, and the next directory load AD's account
expiry. Entra's leave date is optional: it needs the Graph permission
`User-LifeCycleInfo.Read.All` and `IncludeLeaveDates = $true` in the settings file.

### Changed
- **Every report says who it is for, what it helps with and what to do, with less text on
  the page.** Two short lines under each title, *Helps you* and *Do*, with the section's
  audience; the introduction, each panel's explanation and each KPI's wording move behind
  information icons that open on hover, keyboard focus or a tap, close with Escape, and
  print in place. Short KPI notes with a figure stay on the card; Admin pages keep their
  instructions visible. The lines for all 70 reports are in one place (`Pages/Guidance.cs`),
  and a test fails if a report in the navigation has none.

### Added
- **Licensing › Better on pay-as-you-go** (Licensing role): license holders who use
  Copilot but little of what only the license gives, Copilot in Word, Excel,
  PowerPoint, Outlook and Teams, or chat over work content. Choose how little: no
  Premium use, or at most 5, 10 (the default) or 25% of their use. Each person shows
  their use, their Premium and agent interactions, what Copilot Credits would cost
  them a month and the saving against the license; the page totals the saving. The
  credit price is a new setting, **pay-as-you-go cost an interaction** in Admin ›
  Settings (`PaygInteractionCost`, 0.12 by default: 12 Copilot Credits at 0.01), also
  settable with `Invoke-CopilotMaintenance.ps1 -Task SetDashboardSetting`.
- **Licensing › Better with a license** (Licensing role): the reverse of Better on
  pay-as-you-go. People with no Copilot license whose use is charged in Copilot
  Credits, through agents or Copilot Chat over work content, at a monthly rate at or
  above the license cost, with the credits, the difference, the total saving and a
  file to license them (recorded for License action outcomes). *Everyone paying in
  credits* lists them all.
- **Licensing › Fading use** (Licensing role): license holders of at least 90 days
  who used Copilot on at least 4 days a month over the 60 days before the last 30,
  and whose days of use in the last 30 fell by half (or three quarters) but not to
  none: coach them, through the manager each row names, or plan to reclaim before the
  license goes idle. The page shows what their licenses cost a month.
- **Licensing › Licenses on non-person accounts** (Licensing role): Copilot licenses on
  enabled accounts that may not be a person, or not one of the organization's: guests
  (an `#EXT#` sign-in or Entra's user type), sign-ins or display names that read like a
  service, shared, test or room account, and accounts with no manager outside the org
  chart. A second table counts license holders by employee type, each type opening
  its list, for contractors and the like. Disabled and deleted accounts stay on
  Licenses on disabled accounts.
- **Agents › Agents costing credits** (Agents role): each agent's use by people
  without a Copilot license at the time, what it costs in Copilot Credits a month, and
  what that comes to a person, with a suggestion: restrict or retire an agent few use
  that costs a license's worth or more, or license the users of one whose people each
  cost more than a license (Better with a license).
- **Licensing › Overlapping licenses** (Licensing role): people holding the Copilot
  license together with another Copilot-family license: a second Copilot SKU, Copilot
  Studio or its trial, Copilot for Sales or Service and the like. By SKU, with the
  tenant's seats of it, and by person, with when they last used Copilot. It reads a
  new table, `audit.UserLicenseSku`: the license tool now keeps every SKU each person
  holds, not only Copilot's (the same Graph call, no new permission), and replaces it
  on each run.
- **Licensing › Departures ahead** (Licensing role): license holders due to leave in
  the next 7, 30 or 90 days, and those past their date whose account is still enabled,
  with a removal file for the past ones (recorded as leavers for License action
  outcomes). The leave date is the earlier of two new sources: AD's `accountExpires`,
  which the directory load now reads (`audit.UserDirectory.AccountExpiresUtc`), and
  Entra's `employeeLeaveDateTime`, which the license tool reads with the new
  `-IncludeLeaveDates` (`audit.CopilotLicense.EmployeeLeaveUtc`; it needs the optional
  Graph permission `User-LifeCycleInfo.Read.All`; set `IncludeLeaveDates = $true` in the
  settings file for the nightly run).
- **Licensing › Swap list** (Licensing role): each idle license (the revoke rule of
  Upgrade, train or revoke) paired with someone who wants one (its upgrade rule) in
  the same department, the same division, or anywhere in scope; the least-used
  license goes to the keenest user. It counts the swaps, the seats not bought, and
  the people left over on each side, and offers the take-back and give-out files
  (Entra bulk members file or PowerShell script) for the matched pairs only, recorded
  for License action outcomes.

### Fixed
- **The license tool no longer stops on a dropped connection to Graph.** A run over
  64,864 users failed after twenty minutes with *An existing connection was forcibly
  closed by the remote host*, and, since nothing is written until every user has been
  looked up, lost everything it had read. A failed `$batch` request is now retried,
  up to seven times with a growing wait, as a throttled one already was; the log
  shows each retry. The integration test's Graph mock drops its first batch request
  to prove it.

## [2.4.2] - 2026-09-30

Page speed for the top of a large organization, sections shown only to the roles
they belong to, several roles in one grant, and the fixes found in a first
production install of 2.4.0 (2.4.1, not released on its own). Install over 2.4.0:
replace the scripts and the dashboard and run `Install-CopilotAudit.ps1 -Dashboard`
once. It widens one `bi` column in place and adds two indexes to the dashboard
rollups, a minute or two at 70,000 people. No data is reloaded.

### Changed
- **Every page loads in under 7 seconds for a whole organization over a year.** Measured on
  a test database of 70,000 people, 40 million interactions and 70 million resources
  read, as the head of the organization at 180 and 365 days, 20 pages took over 8
  seconds and the slowest never loaded (Governance › Models and grounding, stopped
  by the two-minute query limit). After the fixes the slowest takes 6.6 seconds and 51
  of the 61 take under 3; together they went from 9 minutes to under 2. Each fix was
  checked to return the same figures:
  - **Columnstore indexes on `dash.UserDay` and `dash.ResourceDay`.** Most pages read
    these rollups for the trend and the totals; a year of them now takes a fraction
    of the time. The refresh loads them as before.
  - **The totals behind most pages' headline figures** are aggregated once, not once
    for each figure: 4 seconds to half a second.
  - **Names from Admin › Reference data are joined, not looked up by
    `dash.fnValueName`** in the queries over the facts. The function kept each of those
    queries to one processor, and where it sat in a `GROUP BY` it ran once a row: the
    Governance page's model query took over three minutes.
  - **Use cases** read the classification rules once and count people per use case
    without a distinct count: 22 seconds to under 2. Its totals come from the same
    pass rather than a second one over the facts.
  - **Oversharing hotspots** counts the people per site on its own and the rest per
    site and label: 11 seconds to 3.
  - **Resources read, by type and label**, **What Copilot read, by type**, **Models and
    grounding** and **Apps** group on keys first and name the groups afterwards.
  - **Flagged interactions** reads the flagged records once for the list and the open
    count, rather than twice.
  - **New joiners** finds each person's first use in one pass rather than one lookup a
    person.
- **The license tool asks Graph about twenty users at a time** (`$batch`), retrying any
  Graph throttles, and logs its progress every 1,000 users. One request a user took
  hours for a large tenant, with nothing in the log until the end.

### Added
- **A section with a role is hidden altogether without it.** Adoption (the Adoption
  role), Licensing and Forecasting (Licensing), Security, Compliance, Agents and
  Enablement are left out of the navigation and the start page for anyone without the
  role, their aggregate pages included, and the pages and their API calls are
  refused. This holds for whole-organization viewers too: grant executives the roles
  whose sections they should see. My Copilot, Leadership, Regions, People, App owners
  and Governance stay open to everyone for their own part of the organization.
- **Admin › Access grants several roles at once.** Tick every role the person or group
  should have; the grants list shows one row per person or group with all their
  roles, and a *Remove* beside each.

### Fixed
- **The `bi` refresh no longer fails on a long resource action**
  (*String or binary data would be truncated in table #rsrc, column 'ResourceAction'*),
  found on a 19-million-record CSV import whose longest action was 436 characters.
  Actions are flattened at up to 450; `bi.DimResourceAction` and the refresh's work
  table took 200. Both now take 450, the installer widens an existing
  `bi.DimResourceAction` in place, and the refresh cuts each resource type, action and
  site to the width it is stored in. A test checks every `bi` resource dimension
  against the column it copies.
- **The home page's browser tab** read "Copilot Insights · Copilot Insights". It now
  names the product once; every other page still reads "<page> · Copilot Insights".
- **People with no UPN are left out of the org chart, not only the directory.** They
  were already not loaded (no UPN, no Copilot use), but a manager with no UPN still
  broke the chain: the people under them were loaded with no manager, became tops of
  their own, and dropped out of the scope of everyone above. The directory load now
  gives each person the nearest manager above who has a UPN, and leaves people with
  no UPN out of the `Mgr1`…`MgrN` chain. Takes effect at the next directory load.
- **My Copilot › My use no longer offers "Whole organization" and "Look inside a team".**
  The page is only ever about the viewer, so its filter bar shows the period alone.
- **The user directory load no longer fails after loading.**
  `tools/Export-UsersWithHierarchy-ToSql.ps1` wrapped the list of AD groups granted
  Organization in a second array, so with none of them (always so without the
  dashboard), or with two or more, it stopped with *Cannot process argument
  transformation on parameter 'Group'*. The users were loaded, but the group step
  failed, and with it the nightly run.
- **An account already in a database under another name is used, not added again.**
  `Install-CopilotAudit.ps1 -ServiceAccount` and the dashboard's database grants stopped
  with *The login already has an account under a different user name* when the
  account owned the database (it is `dbo` there, as when setup runs as the service
  account itself) or a DBA had added it by another name. They now find the user by the
  login's SID: an owner needs nothing more, and another name gets the rights under
  that name.
- **Dashboard installer, run again:**
  - a host-name HTTPS binding the first run made without SNI (`New-Website -Ssl` does)
    is switched to SNI, so it can share port 443 with another site's certificate;
  - without `-CertificateThumbprint`, an HTTP binding is added when the site has none,
    so a site first made with HTTPS doesn't end up answering on nothing;
  - `Grant-CopilotInsightsAccess.sql` separates each database's grants with `GO`, so a
    DBA can run the file for several tenants in one go.
- **Dashboard installer: the SQL connection is tried before the site is.** A SQL Server
  certificate the web server doesn't trust now shows as a warning naming
  `-TrustServerCertificate`, rather than as *Something went wrong* on every page.

### Documentation
- DEPLOYMENT.md: which PowerShell runs each script; the SQL Server connection errors
  and what each means; a service account with a password instead of a gMSA; running
  setup as the service account; checking `employeeType` codes before the first load;
  starting from Purview exports before the app registration is approved; what the
  web server needs before the dashboard's installer. Release links point at 2.4.2.
- DASHBOARD.md: every installer parameter, including `-AdminPrincipal` (people) against
  `-AppPoolIdentity` (the site's account); the Hosting Bundle against the SDK; host
  name, DNS and certificate, and starting on the server's own name or HTTP; another
  site on port 443; NTLM only.
- RUNBOOK.md: troubleshooting rows for each of the above.

## [2.4.0] - 2026-09-27

A consistency release. Each figure is now computed in one place, the product
uses one spelling, retries follow one policy, and each page says which dates it
covers. Power BI now honors Organization grants made to AD groups. Nothing is
added for the reader of a report, but several names change, so **2.4.0 is a
fresh install**. There is no upgrade path from 2.3.0: drop the databases (or
point the installer at new ones), install, and run the history load again.

### Setting up
The same commands as 2.3.0; any parameter with License in its name is now spelled
the American way (see the renames below):
parameter used it:

```powershell
.\tools\Install-CopilotJobServer.ps1 -SqlServer SQLPROD01 -ServiceAccount 'CORP\gmsa-copilot$' `
    -TargetDomain users.contoso.com -TenantId contoso.onmicrosoft.com -RegisterApp -Dashboard
.\Invoke-CopilotPipeline.ps1 -History
# web server
.\dashboard\Install-CopilotInsights.ps1 -PackagePath .\copilot-insights-v2.4.0.zip -SqlServer SQLPROD01 `
    -AdminPrincipal 'USERS\Copilot-Insights-Admins' -GrantDatabaseAccess
```

### Changed: one spelling, License (breaking)

- **Tables and views:**
  - `bi.DimLicenceStatus` → `bi.DimLicenseStatus`
  - `bi.FactLicenceChange` → `bi.FactLicenseChange`
  - `bi.LicenceChanges` → `bi.LicenseChanges`
  - `bi.LicenceStatuses` → `bi.LicenseStatuses`
  - `dash.LicenceAction` → `dash.LicenseAction`
  - `dash.LicenceContract` → `dash.LicenseContract`
- **Columns, dashboard settings and Power BI names:**
  - columns such as `LicenseStatusKey`, `CopilotLicenseToday` and `LicenseChangeCount`;
  - the dashboard settings `LicenseCurrency` and `LicenseMonthlyCost`;
  - the Power BI table `LicenseChanges`.
- **Script parameters:**
  - `-LicenseDatabase` (Install-CopilotAudit, Install-CopilotJobServer, Add-CopilotTenant);
  - `-LicenseEventDatabases` (Install-CopilotAudit, Invoke-CopilotMaintenance);
  - `-SkipLicenseDatabase`;
  - `-SessionLicenseDatabase` (the backfill and the CSV import);
  - `-LicenseEventDatabase` (Export-CopilotSessionCsv);
  - the matching key in `copilot-audit.settings.psd1`.
- **Text:** every page, guide and message now says license.

### Changed: American spelling throughout

- **Every other British spelling,** after License: organization, honor,
  recognize, catalog, behavior, labeled, pseudonymize and the rest, in names
  and text alike.
- **Names that change:**
  - the Power BI role *Organisation* → *Organization*;
  - `dash.UserDay.LabelledContent` → `LabeledContent`;
  - the privacy mode value `Pseudonymise` → `Pseudonymize`.
- **Not changed:** values that are Microsoft's own, such as Graph's
  `cancelled` status and every field name in the audit records.

### Changed: computed once

- **Premium use and the use case are stored on each interaction.** Premium use is
  whether an interaction needed the Copilot license. They are two new columns,
  `bi.FactInteraction.PremiumUse` and `UseCaseKey`, written by the bi refresh.
  - The dashboard's rollups, the use-case reports, `bi.Interactions` and the
    Power BI model all read these columns. Before, each one applied the rules
    itself, so a rule change could leave one figure disagreeing with another.
  - An integration test checks that the stored value, the view and the rollups
    agree with the rule.
- **One retry policy.**
  - A digest or scheduled extract that fails is tried again an hour later,
    three tries in all, and then waits for its next period. Before, digests
    were marked sent after a failure and extracts were not retried. Manager
    and personal digests already worked this way.
  - Webhooks retry on the spot, after 5 and then 20 seconds, but not when the
    address or payload is wrong (a 4xx other than 408 or 429).
  - The status line shows each try.
- **Extracts are dated in the reporting time zone,** like every other figure.
- **Each page says which dates it covers.** Pages that don't follow the period
  filter now show *This page: …* in the filter bar, where the period normally
  appears. These are Actions, the forecasts, unused licenses, leavers and the
  rollout-wave cohorts. Before, a sentence in the notes said so, in different
  words on each page.
- **Chart text is the same size in every panel.** A chart in a half- or
  third-width panel is drawn at that panel's width instead of being scaled
  down, and no chart scales up past 1.3 times. Before, text in the smaller
  panels came out about half the size.

### Added

- **Power BI honors Organization granted to an AD group.**
  - The nightly directory load expands every group granted Organization into
    its members, nested groups included, and writes them to the new table
    `audit.GroupMember`, rewritten every night.
  - `bi.OrgSecurity` gives those members the whole organization, as the
    dashboard already did at sign-in. Before, only people granted Organization
    by name, and the top two levels, saw everyone in Power BI.
- **Admin › Alerts and digests can run the scheduled checks for one tenant or all of them.**
- **The dashboard guide states what the product writes.**
  - `docs/DASHBOARD.md` has a section on what the product reads from
    Microsoft 365 (read-only) and a table of everything it writes.
  - It writes only to its own database, except for license changes, which
    apply only after someone approves them.
- **`tools/dev`.** The UI layout audit and the generator for
  `docs/SCHEMA.md` are now in the repository, with a release checklist
  (`tools/dev/README.md`).

### Fixed

- **A change of app category reaches every day.** Changing an app's category
  (`Invoke-CopilotMaintenance -Task SetAppCategory`, without `-Apply`) used to
  change only the days loaded afterwards. Now the next bi refresh corrects
  Premium use on every earlier interaction of that app, and the next dashboard
  refresh rolls up again from that app's first day, Copilot Chat counts included.
- **Admin › Alerts and digests, running the checks for every tenant,** no longer leaves the request on the
  last tenant it ran.
- **PSScriptAnalyzer:**
  - Functions that call ShouldProcess now declare it, so `-WhatIf` reaches them
    (Install-CopilotJobServer).
  - Empty `catch` blocks now log why they are empty.
  - Plural function names are renamed.
  - A parameter named `$sender` (an automatic variable) is renamed.
- **Encoding:** two test files with non-ASCII text are now saved with a BOM, so
  Windows PowerShell 5.1 reads them correctly.

### Tests and CI

- **Script order:** `Test-SqlScriptOrder.ps1` fails the build when a script
  adds a column above the CREATE TABLE of its own table, which a fresh install
  skips; the retry columns of `dash.Extract` were the case it found.
- **Spelling:** `Test-Spelling.ps1` fails the build on a British spelling
  anywhere in the code, the SQL, the Power BI model or the guides, so 2.4.0's
  renames stay done.
- **Pages vs. guide:** `Test-OperationsGuide.ps1` checks all 61 report pages
  against the page table in `docs/DASHBOARD.md`, in both directions.
- **New checks:**
  - `Test-UserDirectory.ps1`: group expansion.
  - `Test-SqlIntegration.ps1`: group grants in `bi.OrgSecurity`, and stored
    Premium use.
  - The dashboard's unit tests: the retry policy.
- **Analyzer:**
  - CI runs PSScriptAnalyzer with `PSScriptAnalyzerSettings.psd1` and now fails
    on warnings as well as errors.
  - Rules that don't fit are excluded in that file, each with its reason.
- **CI actions:**
  - checkout v7
  - setup-python v7
  - setup-dotnet v6
  - upload-artifact v7
  - download-artifact v8

## [2.3.0] - 2026-09-27

The dashboard becomes something a Copilot programme can be run from: alerts and
digests by email and to Teams or ServiceNow, triage and investigations for
security and compliance, licence planning from budget to rollout waves, with
recommendations based on use that needs the Premium licence, and an admin page
for every setting. A ready-made Power BI model ships with the release, one
dashboard can span several Microsoft 365 tenants, and Copilot Studio's build
and publish activity is loaded with the licence events. The pipeline still
asks for the same three read-only Graph permissions.

### Setting up

The same two commands on the job server as in 2.2.0, then the dashboard and the
Power BI model:

```powershell
.\tools\Install-CopilotJobServer.ps1 -SqlServer SQLPROD01 -ServiceAccount 'CORP\gmsa-copilot$' `
    -TargetDomain users.contoso.com -TenantId contoso.onmicrosoft.com -RegisterApp -Dashboard
.\Invoke-CopilotPipeline.ps1 -History
# web server
.\dashboard\Install-CopilotInsights.ps1 -PackagePath .\copilot-insights-v2.3.0.zip -SqlServer SQLPROD01 `
    -AdminPrincipal 'USERS\Copilot-Insights-Admins' -GrantDatabaseAccess
```

Then open `powerbi\CopilotInsights\CopilotInsights.pbip` in Power BI Desktop and
set its two parameters. `docs/DEPLOYMENT.md` walks through all of it, and
`docs/OPERATIONS.md` covers everything after.

### Upgrading from 2.2.0

1. Back up the databases, and replace the scripts with this release's (keep `copilot-audit.settings.psd1` and `logs`).
2. Run `.\Install-CopilotAudit.ps1 -SqlServer <server> -Dashboard` once. It installs the new objects, catalogues the values of every record flattened before, and rebuilds the dashboard's rollups once with Premium use. Nothing else needs running.
3. Run the dashboard installer again with the new zip.
4. Replace a hand-built Power BI model with the one in `powerbi\`, or add the new `bi` views to yours.

From its first run, the nightly licence-event load also asks for Copilot Studio's authoring operations, and records the wider set of operations in the licence-event database. Authoring records from before the upgrade are not fetched.

### Added

**Operations**

- **Email** from the dashboard: Exchange Online with the mailbox's password or OAuth (`SMTP.SendAsApp`), or any SMTP server on any port with STARTTLS or implicit TLS and a user name and password. Passwords and secrets are encrypted by SQL Server and read only through procedures.
- **Alerts:** pipeline failures and stuck runs, stale data, the app certificate nearing expiry (30, 14 and 3 days), security signals against thresholds and 28-day averages, drops and spikes in a department's use, the licence pool running out, licences on disabled accounts, and agents used for the first time. Each goes to its own recipients, fires once per occurrence, and is written to the Windows Application log.
- **Webhook:** every alert also posted to Teams (an adaptive card) or as JSON for ServiceNow and the rest.
- **Digests:** scheduled Leadership, Adoption, Licensing, Security and Value digests (aggregates only); manager digests to every manager of their own organisation; and a weekly personal email anyone can ask for. Failed manager and personal sends are retried.
- **Scheduled extracts:** aggregate CSV files written to a folder or share.
- **A read-only data API**, `/api/v1`, with the pages' sign-in, scope and roles.
- **Privacy mode** (nobody named; Power BI's users pseudonymised) and **retention** of logs and stored JSON.

**Licensing and planning**

- **Premium use:** each licensed interaction is Premium (Copilot in Word, Excel, PowerPoint, Outlook or Teams, or Chat over work content) or free (web Copilot Chat, agents). *Train* and *revoke* now look at Premium use, so a licence used only for web Copilot Chat is flagged. **Use ranking** ranks everyone by general, free and Premium use.
- **Licence pool** (seats bought, assigned and used), **chargeback** by department and other attributes, and **licences on disabled or departed accounts**, from the licence tool's new reads of subscriptions, account state and user type.
- **Budget and renewal:** contracts, their cost and renewal dates, and the seats the use supports.
- **Rollout waves:** everyone without a licence, in order, split into waves with their own files.
- **Licence action outcomes:** every export tracked to whether it was applied, the licences reclaimed and whether new ones are used.
- Licence changes as an **Entra bulk-members file** or a **PowerShell script** for an administrator to apply.

**Security and compliance**

- **Triage** of flagged interactions: new, investigating, closed or false positive, with an owner and a note.
- **Guests and external users**, by home organisation.
- **Person record:** one person's full record and interactions, downloadable, for data-subject requests and investigations; open in privacy mode, and audited with whose record it was.
- **Oversharing hotspots:** the sites Copilot read from, by reach and sensitivity.

**Leadership, adoption and enablement**

- **Board pack** (printable), **use cases**, **value and time saved**, and **targets** with their progress.
- **Leaderboard** of departments, **new joiners' time to first use**, **drops and spikes**, **training effect** and **champion** suggestions.
- **Job families** from job-title rules.
- **Events** (rollout waves, training, outages) drawn on every trend chart.
- **Saved views** and a personal start page.

**Agents**

- **Build and publish:** Copilot Studio agents created, published, shared, changed and deleted, from Copilot Studio's own audit records (`audit.AgentEvent`, `bi.FactAgentEvent`), loaded with the licence events at no extra search cost.
- **Agent inventory** with owners and first use.

**Administration**

- Admin pages for **email**, **alerts and digests**, **targets and assumptions**, **privacy and retention**, **value names**, **classifications and events**, **scheduled extracts**, **training records** and **directory quality**; Health shows the app certificate and the audit searches waiting. Every setting is stored in SQL.
- **Value names:** a catalogue of every distinct value of 23 coded columns (capped at 10,000 each), named in the dashboard, by CSV or from PowerShell, and shown in Power BI.

**Several tenants**

- Each tenant keeps its own app registration and databases; `tools\Add-CopilotTenant.ps1` adds one, the nightly run loads each in turn, and the dashboard spans them with a tenant switcher and a group overview. The dashboard installer's `-Tenant` writes the list and grants access in every tenant's database.

**Power BI**

- **A ready-made model**, `powerbi/CopilotInsights`: a Power BI project over every `bi` view, with relationships, measures including Premium use and the three rankings, descriptions, and an *Organisation* row-level-security role from the org chart. Opened and refreshed in Power BI Desktop against the demo database, where its figures matched the dashboard's.
- New views: `AgentEvents`, `OrgSecurity`, `ValueNames`, `LicensePool`, `DepartmentWeek`, `UseCases`, `JobFamilies`, `EventMarkers`; `Interactions` gains `PremiumUse` and `UseCaseKey`.

**Documentation**

- `docs/OPERATIONS.md`, the operations guide, kept complete by `tests/Test-OperationsGuide.ps1`.

### Changed

- **Sign-in:** nothing in a URL changes who the viewer is (the Development-only view-as is removed), and a person with a SID on record can only be the account with that SID.
- **Charts show every label whole:** margins and label columns fit the labels, and long names wrap instead of being cut short; hover gives each mark's figures.
- The pipeline records each run and step (`audit.PipelineRun`), with the certificate it signed in with.
- Incremental loads accept more operations than their database recorded (never fewer), so a release can widen a load.

### Fixed

- **Privacy mode** could be undone in Power BI: `bi.OrgSecurity` paired real sign-ins with the pseudonymised users, and OneDrive site names and licence administrators were shown. All three are now hidden in privacy mode.
- *Remove* and other confirmed buttons in the admin pages did not ask before acting.
- The IIS installer now accepts the release's dashboard zip.

## [2.2.0] - 2026-09-27

Setting up is now two commands on the job server, with nothing typed into SQL
or clicked through in the Entra portal. The rest of the release: every field in
the audit record is flattened and carried into `bi`, a web dashboard for every
persona with forecasts and licence recommendations, and sign-in matching when
the web servers and the users are in different domains.

### Setting up

```powershell
.\tools\Install-CopilotJobServer.ps1 -SqlServer SQLPROD01 -ServiceAccount 'CORP\gmsa-copilot$' `
    -TargetDomain users.contoso.com -TenantId contoso.onmicrosoft.com -RegisterApp
.\Invoke-CopilotPipeline.ps1 -History
```

`docs/DEPLOYMENT.md` walks through both, step by step.

### Upgrading from 2.1.0

1. Back up both databases.
2. Replace the scripts with this release's.
3. Run `.\Install-CopilotAudit.ps1 -SqlServer <server>` once. It upgrades every object, flattens every record again (the flattened table gains columns), and rebuilds sessions and `bi` in full.
4. Refresh the Power BI model in full, and add the new `bi` views if you want them.
5. To move from a hand-written `Run-Nightly.ps1` to the shipped runner, run `tools\Install-CopilotJobServer.ps1` with the values that script used. It writes the settings file and re-registers the task.

### Added

- **One-command provisioning.**
  - `tools/Install-CopilotJobServer.ps1` sets up the job server: the certificate (self-signed, or yours by thumbprint), the service account's Read on its private key, *Log on as a batch job*, the gMSA check, connectivity to Entra and Graph, both databases, the app registration, a settings file (`copilot-audit.settings.psd1`) and the nightly scheduled task. It is idempotent: run it again with no parameters, and it redoes only what is missing, including renewing a certificate within 30 days of expiry.
  - `tools/New-CopilotAuditApp.ps1` registers the Entra app from PowerShell. It asks for the three Graph application permissions and nothing else, grants their admin consent and uploads the certificate, keeping any certificate already there.
  - `Invoke-CopilotPipeline.ps1` replaces the hand-written nightly script. It runs the four nightly steps from the settings file, each in its own process, stopping at the first failure. With `-History`, it loads and builds the history in one resumable command.
- **The reporting time zone is a setting.** `Install-CopilotAudit.ps1 -ReportingTimeZone` stores it in both databases (`audit.PipelineSetting`, read through `audit.ReportingTimeZone()`), and every procedure uses it. It replaces editing the default in five scripts. It is refused once records are loaded, so history can't be cut in two zones.
- **`Install-CopilotAudit.ps1`**: creates the databases, installs every object in dependency order, grants the service and reporting accounts, and builds whatever the data calls for (licence events, the first full build, the 2.2.0 re-flatten). **`tools/Invoke-CopilotMaintenance.ps1`**: status, rebuilds, app categories, roles, dashboard settings, agent and label names, and JSON retention, each written to the dashboard's audit log. Nothing day to day needs SQL typed by hand.
- **Every informative field of the audit record is flattened.** Typed columns are named after their JSON paths. Each accessed resource and each context item is a row of its own (`audit.RawLogAccessedResource`, `audit.RawLogContext`). Fields that never carry information are counted per combination in `audit.RawLogRecordShape`, and the flatten raises a note if one ever takes a second value. `OrganizationId` stays on every row for a multi-tenant future.
- **In `bi`:**
  - dimensions for licence type, sensitivity label, resource type, resource action and site;
  - `bi.FactAccessedResource`, one row per resource an interaction read, with its site and whether it was blocked;
  - on the interaction fact: licence type, label, message count, memory updates, deferred data-loss checks and agent-to-agent calls;
  - views: `AccessedResources`, `LicenseTypes`, `SensitivityLabels`, `ResourceTypes`, `ResourceActions`, `Sites`.
- **Forecasting and licence recommendations** in the dashboard. Weekly series are projected 13, 26 or 52 weeks ahead by damped-trend exponential smoothing, with 95% intervals. The recommendations are priced by a monthly licence cost set in Admin:
  - upgrade proven Copilot Chat users;
  - train light Premium users;
  - revoke licences unused for 30 days, and reassign them;
  - the right licence count for the next quarter.

  Each comes with the named list behind it, for the Licensing role.
- **More personas and reports:**
  - *My Copilot*, every employee's own use against the organisation's median;
  - licence changes: time held before removal, removals from people still using it, licences given back;
  - a leadership scorecard;
  - retention and habit cohorts;
  - signals and labeled content by unit;
  - agent hand-offs;
  - conversation depth;
  - governance controls;
  - regions and working patterns;
  - workforce attributes and managers' teams;
  - app owners' pages.

  All come from the same three Graph permissions and on-premises AD.
- **Web servers in one domain, users in another.** The directory load keeps each account's SID (`audit.UserDirectory.Sid`, `dash.Person.Sid`), and the dashboard matches a Windows sign-in by it. The users' domain isn't contacted at sign-in.
- **The top of the organisation is found.** With no `OrgTopUpn`, the dashboard uses the one person with no manager who has at least half the directory under them.
- **Copilot Insights, a web dashboard** (`dashboard/CopilotInsights`): ASP.NET Core 10
  Razor Pages in IIS on Windows Server 2022+, Windows sign-in, reading `bi` and a new
  `dash` schema. Pages for eight personas - Leadership, Adoption, Licensing, Security,
  Compliance, Agents, Enablement, Governance - with server-drawn charts, periods of 7,
  14, 30, 90, 180 or 365 days, and every list of people paged in SQL, searchable,
  sortable and exportable to CSV.
- **A security model from the org chart.** The top of the organisation (`OrgTopUpn`) and
  their direct reports see everything, as does anyone granted *Organization*; everyone
  else sees themselves and the people under them, at any depth, and can look inside
  their own part only. Named lists need a persona role and stay in scope. Groups smaller
  than five are folded together. The navigation and start page list only what the
  viewer can open. Every view, refusal, export and admin change is logged.
- **An admin module:** settings and the top of the organisation, role grants to people
  or AD groups, effective-access checks, agent and label names, app categories, pipeline
  health with a manual refresh, and the audit log. The first administrators come from
  the site's configuration (`-AdminPrincipal`), so there is always a way in.
- `sql/Create-CopilotDashboardSchema.sql` and `sql/Create-CopilotDashboardProcedure.sql`:
  the `dash` tables, `dash.fnScopeUsers`, `dash.Agent`, and `dash.usp_RefreshDashboard`,
  which rebuilds the org closure from `audit.UserDirectory` and the daily per-person
  rollups (`dash.UserDay`, `dash.ResourceDay`) from a given day. The backfill's
  `-Incremental` run and the CSV importer call it after `bi.usp_RefreshBi` when it is
  installed. The dashboard's account can run it without ALTER on its tables.
- `dashboard/Install-CopilotInsights.ps1`: IIS role services, the Hosting Bundle check,
  the site files, `appsettings.Production.json`, app pool and site, Windows
  authentication, and the database grants. Idempotent.
- `dashboard/demo/New-InsightsDemo.ps1`: a synthetic 2,317-person company built with the
  repository's own scripts, with one person per persona role, to try every page and the
  security model on.
- Tests: section 14 of `Test-SqlIntegration.ps1` (levels, the closure with a
  self-managed top, a manager loop and a missing manager, scope, rollups against the
  facts, labels and sites, incremental refresh, a refresh without ALTER), and
  `dashboard/CopilotInsights.Tests` for the access rules, paging, periods, CSV export and
  charts. CI builds, tests and publishes the dashboard.

### Changed

- **Flattening finds its batches faster.** The records to do are keyed once at the start, rather than found in the columnstore for each 200,000-record batch. At 40 million records that search was half the flatten, which now takes about 6½ hours instead of about 10.
- **Adoption can't pass 100%.** The Power BI starting-point measure `[Active licensed users]`, and the dashboard, count only people who still hold a licence at the end of the period (or of each week) and used Copilot while licensed. Before, someone whose licence was removed during the period counted as active and licensed, but not in `[Licensed users]`.

### Tested at 40 million interactions

70,000 people, 17,692 licensed, a year of records: flattening in 6 h 28 min, sessions in 32 min, `bi` in 43 min, the dashboard's rollups in 96 s; a nightly run from 48 hours back in about 7½ minutes. Counts agreed across `audit`, `bi` and the dashboard. Every dashboard page opened in under 9 seconds for 180 days, viewed as the top of the organisation, after fixes to the pages that took up to 105 seconds. `docs/DEPLOYMENT.md` has the figures and the space each table takes.

### Documentation

- `docs/DEPLOYMENT.md`: the 40-million-interaction test under *What has run in the lab*, and the space table, step 11's time and the nightly cost updated from it.
- `docs/DEPLOYMENT.md` leads with the two setup commands. Steps 2-4 and 12-13 now describe what the scripts do, with the manual alternatives for split teams. The certificate, private key, batch-logon right, scheduled task and time zone need no hand steps.
- `docs/DASHBOARD.md`: servers in one domain and users in another. Which trust direction is needed for what, how sign-ins are matched, grants from the users' domain, and Kerberos across a forest trust.
- `docs/DASHBOARD.md`: every page by persona, who sees what, periods, paging and
  exports, the IIS install, enrolling the first administrator, running it, and what is
  not yet proven. `docs/DEPLOYMENT.md` Phase 7 (steps 22-24), RUNBOOK section 5f, and
  the `dash` schema in `docs/SCHEMA.md`.
- `docs/SCHEMA.md`: every table and view, column by column - type, NULL,
  default, key, indexes and the DDL's own notes - with the fourteen scripts
  that create them, what each creates, where it runs and whether it runs by
  itself. Generated from the lab databases' metadata after the 2.1.0 upgrade.
  Linked from the README and `docs/DEPLOYMENT.md`.
- `docs/DEPLOYMENT.md`: the lab's upgrade from 2.0.0 to 2.1.0 (scripts,
  row counts, and the shared shredding function reproducing every existing
  interaction row), the CSV import test, a "new release" row under Running
  it, and the CSV importer on a real portal export under Not yet proven.

## [2.1.0] - 2026-09-25

History can now come from Purview's own audit log exports: point the
importer at a folder of CSV files, overlapping ranges and all, and the
records land exactly as the Graph backfill stores them - so a database can
start from exports, add history older than the API's 180 days, or both. And
a step-by-step deployment guide, `docs/DEPLOYMENT.md`.

### Upgrading from 2.0.0

Nothing to do by hand. The next `Invoke-CopilotAuditBackfill.ps1` run
installs the shared shredding function and the updated merge procedure, and
the CSV importer creates its own tables the first time it runs. New installs
follow `docs/DEPLOYMENT.md`.

### Added

- **Importing Purview CSV exports.** `tools/Import-CopilotAuditCsv.ps1 -Path <folder>`
  loads audit log exports from the Purview portal into `audit.CopilotAudit` and
  `audit.CopilotInteraction`, in the shape the Graph backfill stores, so the
  flattened table, sessions and `bi` work on them unchanged. Exports may
  overlap and repeat each other: one row per `RecordId` is kept, and a record
  already loaded wins. Files already imported are skipped by SHA-256; rows
  that can't be loaded (cut-off JSON from a file saved in Excel, no ID, no
  time) are listed in `audit.CopilotCsvReject`. The files are read by the
  importer, not SQL Server. A database can start from CSV files alone:
  `-CoveredThroughUtc` records the range, and `-Incremental` continues from
  it. `sql/Create-CopilotCsvImport.sql` holds the tables and
  `audit.usp_MergeCopilotCsv`. RUNBOOK section 5e. Tested on the lab's
  records reshaped to the export's format, not yet on a file downloaded from
  the portal: import one real export and check its summary first.

### Changed

- The JSON-to-`audit.CopilotInteraction` shredding lives in one inline
  function, `audit.fnShredCopilotInteraction` (in
  `sql/Create-CopilotAuditSchema.sql`), used by finalize, the incremental
  merge and the CSV merge. It was written out twice before; the output is
  unchanged.
- Finalize refuses once CSV imports are merged, as it does once incremental
  loads are: rebuilding from its staging table would drop them.
  `audit.CopilotAudit` gains `CsvImportId` for lineage, and
  `audit.CopilotBackfillRange` gains `Source` (`'CSV'` when an import recorded
  the range).

### Tests

- `tests/Test-CsvImport.ps1` (new, in CI): the reader against both export
  formats, quoted fields with commas, doubled quotes and line breaks, the
  Graph path's column mapping, the compressed JSON, rejected rows and their
  line numbers, and operation matching.
- `Test-SqlIntegration.ps1` section 13: overlapping exports of section 11's
  records into a new database give the same `audit.CopilotInteraction`, the
  same times, UPNs and JSON as the Graph path; re-running imports nothing; a
  new file adds only its new record and lists its cut-off row; the covered
  range is recorded and widened; finalize refuses afterwards; over the Graph
  path's own records nothing is added and its range is left alone; and an
  unfinalized backfill is refused.

### Documentation

- `docs/DEPLOYMENT.md`: a step-by-step deployment guide for a new install -
  decisions to make first, the app registration and certificate, the job
  server and SQL Server, the history load, the AD directory and licences, a
  nightly script and its scheduled task, the Power BI model, and Copilot in
  Power BI (tenant settings, model descriptions, AI instructions, verified
  answers). It records what has run in the lab and what hasn't yet run
  anywhere. Linked from the README.

## [2.0.0] - 2026-09-24

User attributes now come from on-premises Active Directory, with Graph used
for licences only - three Graph permissions instead of four, and none for
profiles. And the nightly load stops redoing all of history: at 40M
interactions it went from about 31 minutes to about 74 seconds, with
identical results.

### Setting up

The app registration needs three Microsoft Graph application permissions:
`AuditLogsQuery.Read.All`, `User.Read.All` and `LicenseAssignment.Read.All`.
Schedule three jobs daily, in this order:
`tools/Export-UsersWithHierarchy-ToSql.ps1` (on a machine that reaches the
trusted domain; check the match percentage it reports on the first run),
`tools/Update-CopilotAuditEnrichment.ps1`, then
`Invoke-CopilotAuditBackfill.ps1 -Incremental`. README and RUNBOOK
(sections 5b-5d) have the details.

A database built by 1.x upgrades in place: re-run the enrichment, session
and `bi` scripts in `sql/` (the procedures refuse to run until then), load
the user directory, and build sessions once with no `@SinceUtc`.

### Added

- **Incremental sessions.** `audit.usp_BuildCopilotSessions @SinceUtc` rebuilds
  only from local midnight of that day: a session never crosses midnight,
  so nothing earlier can change. Those sessions are replaced, each stream's
  numbering carries on from its last kept session, and every week containing
  a rebuilt day is recomputed from `audit.CopilotSession` (so a week that
  straddles the day counts its kept sessions). The result equals a full
  rebuild over the same rows, except that kept sessions keep the directory
  attributes and licence flag they were built with. `-Incremental` passes
  the load's start; an incremental build is refused if the last build used
  different settings. `audit.CopilotSessionRun.RebuiltFrom` records the day
  (NULL for a full build).
- **`bi.FactSession` follows the session builds** instead of being rebuilt
  whole on every refresh: the days incremental builds rebuilt, or every
  session after a full build renumbered them (`bi.RefreshRun.SessionRunId`).

### Fixed

- `bi.usp_RefreshBi` scanned all of `audit.RawLogFlattened` on every partial
  refresh: once to find its window (an `@SinceUtc IS NULL OR ...` predicate
  that cannot seek), and again to read it (a plan cached from the first,
  month-sized full build). Both now seek.
- `bi.FactLicensedDay` is built by turning each licence period into its range
  of days, instead of testing every date against every period.

### Performance

Measured on 40M synthetic interactions (70,000 users, 18,000 licensed, a year
of data; 8 cores, 31 GB RAM):

| Nightly step | Before | After |
|---|---|---|
| Sessions and weekly rollup | 1,697 s (full rebuild) | 44-47 s (last 48 h) |
| `bi` 48-hour refresh | 158 s | 27 s |
| Largest single statement's tempdb (sessions) | 11.9 GB (23.6 GB in all) | 1.9 GB |

An incremental build over a full one left all 7,382,589 sessions and
5,545,894 weekly rows identical. The nightly cost now follows the window,
not the history kept. The new indexes on `audit.CopilotSession` take 0.75 GB
at that size.

### Changed (breaking)

- **User attributes come from on-premises AD, not Entra.** The new
  `tools/Export-UsersWithHierarchy-ToSql.ps1` reads every user in a trusted
  domain and replaces `audit.UserDirectory` in one transaction: display
  name, mail, employee type, title, department, division, office, city,
  country, company, manager, whether they manage anyone, whether the account
  is enabled (every account is loaded; there is no enabled filter), and the
  management chain from the top down (`Mgr1`..`Mgr15`, `OrgDepth`).
  Sessions, `bi.DimUser` and the adoption views read it instead of
  `audit.UserProfile`. It binds as the identity running it, needs no Graph
  permission, and runs on Windows PowerShell 5.1 or PowerShell 7. After
  loading it reports how many audit users it matched by UPN, and by mail.
- **`tools/Update-CopilotAuditEnrichment.ps1` reads licences only.** No
  profiles, managers or administrative units, so it no longer writes
  `audit.UserProfile` or `audit.AdministrativeUnit` (left in place on
  existing databases; nothing reads them). Its default scopes are
  `User.Read.All` and `LicenseAssignment.Read.All`; `-SkipProfiles` is
  accepted and ignored.
- **The app registration needs three permissions, not four:**
  `AuditLogsQuery.Read.All`, `User.Read.All`, `LicenseAssignment.Read.All`.
  Remove `Organization.Read.All` and `AdministrativeUnit.Read.All`.
- **`bi.DimUser` (`bi.Users`)** gains `EmployeeType`, `IsManager`,
  `ManagerName`, `OrgDepth` and `OrgLevel1`..`OrgLevel15` - the org chain as a
  ragged hierarchy for the model - and loses Entra's `UserType`. Re-run
  `sql/Create-CopilotBiSchema.sql` to upgrade in place; the procedure refuses
  to run against the older table. `DirectoryStatus` is `Found` for users in
  AD.
- `audit.vCopilotAdoption` returns `Division`, `Office`, `EmployeeType` and
  `AccountEnabled` from AD in place of `OfficeLocation` and `UserType`.

### Tests

- `tests/Test-UserDirectory.ps1` (new, in CI): the chain from the top down,
  a chain through a disabled manager and through a manager of a type not
  loaded, loops and missing managers, the type filter and map, disabled
  accounts loaded and flagged, skipped rows counted, `-MaxLevels`. Runs on
  Windows PowerShell 5.1 and PowerShell 7.
- `Test-SqlIntegration.ps1` section 8: the licence tool calls only
  `/subscribedSkus` and `/users/{upn}` and creates no Entra profile table;
  the AD rows load through the tool's own writer, a second load replaces the
  first, the match report counts UPN and mail matches, and the adoption
  views take departments from AD. Section 12 checks the org chain reaching
  `bi.DimUser`.
- `Test-SqlIntegration.ps1` sections 10 and 12, incremental sessions: after
  a new prompt, an incremental build equals a full rebuild column for column
  (sessions and weeks, including a week straddling the rebuilt day); earlier
  sessions keep their keys; numbering carries on; a build under different
  settings is refused; and `bi.FactSession` stays equal to the sessions
  through incremental, full and no session builds.

## [1.6.0] - 2026-09-24

A star schema for a Power BI semantic model, kept current by every
incremental load.

### Added

- **The `bi` schema: a star schema for a Power BI semantic model.**
  `sql/Create-CopilotBiSchema.sql` and `sql/Create-CopilotBiProcedure.sql`
  add four facts - interactions, sessions, licence changes, and licensed
  user-days for the adoption denominator - and their dimensions (date with
  the Saturday-Friday week, user, app with its category, agent, model, SKU,
  licence status), with integer keys that stay stable across refreshes. A
  model imports the views (`bi.Interactions`, `bi.Users`, `bi.Calendar` ...),
  which leave out lineage; the columns that are one value per row (RecordId,
  ThreadId, resources, URLs, labels, JSON) are left in `audit.*`.
  - `bi.usp_RefreshBi` rebuilds the interactions from `@SinceUtc`, a month at
    a time, and the smaller facts whole. `-Incremental` calls it after the
    other derived tables, with the load's start.
  - Each interaction carries the licence held at the time: from the licence
    history (`@LicenceEventDatabase`, the same rule as sessions), else from
    the enrichment's `LicensedSinceUtc`, else Unknown.
  - `ActivityHour`, local time to the hour, is the column for the model's
    incremental refresh.
  - A partial refresh in a different reporting time zone from the last one is
    refused; it would mix zones in one table.
  - The agent dimension reads `CopilotEventData.AgentId` when a record has
    one, and otherwise the agent named in `AppIdentity`
    (`Copilot.Studio.<env>-<tenant>-<schema name>`, `MicrosoftAgent.<...>`).
    On a live tenant AgentId was empty on every row, Copilot Studio agents
    included, so without this every agent interaction would have read
    "(no agent)". `AgentSource` says which it came from.

### Tests

- `Test-SqlIntegration.ps1` section 12 builds the schema over sections 8-10's
  data: every key resolves; licence at the time of use from history, from
  `LicensedSinceUtc`, and Unknown; local dates and hours either side of
  midnight; the calendar's week; sessions, licence changes and licensed days;
  a partial refresh rewrites its window only and keeps keys stable; a full
  rebuild re-registers nothing; and the time-zone and licence-database
  refusals. It also covers agents named only in `AppIdentity` (Copilot Studio
  and Microsoft), an `AgentId` taking precedence, and the schema script
  upgrading an older `bi.DimAgent` in place - the path a fresh test database
  never takes, which failed on the first live install.

## [1.5.0] - 2026-09-24

Incremental loads: a finalized database kept current on a schedule, so a
semantic model refreshing daily has something new to refresh.

### Added

- **`-Incremental`: keep a finalized database current on a schedule.** The
  backfill covers one fixed range, and finalize rebuilds everything from it;
  nothing kept the tables current after that, so a semantic model refreshing
  daily had nothing new to refresh. Each `-Incremental` run loads from where
  the data ends - the last load's end, or the backfill's - up to the start of
  the current hour, and appends instead of rebuilding.
  - Every load re-searches the `-LookbackHours` (default 48) before its start.
    Microsoft commits to no delivery time for audit records (core services
    typically 60-90 minutes), so a record that arrives late is picked up by the
    next load. Records already present are counted, never duplicated.
  - The engine runs unchanged against its own `audit.CopilotLoadWindow` and
    `audit.CopilotLoadStage`; `audit.CopilotLoad` logs each load. A run that
    stops part-way resumes the same load next time, and a run with failed
    windows exits non-zero rather than leaving a silent hole.
  - `audit.usp_MergeCopilotLoad` (`sql/Create-CopilotLoadProcedure.sql`,
    installed automatically) checks the load covers its range with no gap, then
    appends the new records to `audit.CopilotAudit` (with a `LoadId` for
    lineage, added in place on older databases) and `audit.CopilotInteraction`
    in one transaction, and empties the load tables.
  - Afterwards it refreshes whichever derived tables are installed: the
    flattened table and licence events from the load's start, then sessions
    (`-SessionLicenceDatabase` passes the licence history). `-SkipPostProcessing`
    stops after the merge.
- **App-only sign-in** with `-ClientId` and `-CertificateThumbprint`, so a
  scheduled task can run with nobody to sign in. Needs the Microsoft Graph
  application permission `AuditLogsQuery.Read.All`.
- RUNBOOK section 5b: the app registration and the scheduled task, with every
  permission one app registration needs to run all of it. All are Microsoft
  Graph application permissions, admin-consented and read-only:

  | Permission | Needed for |
  |---|---|
  | `AuditLogsQuery.Read.All` | The backfill and `-Incremental` loads (Copilot records and licence events). Enough on its own without the enrichment tool. |
  | `User.Read.All` | Enrichment: profiles, Division, Copilot licences, managers. |
  | `Organization.Read.All` | Enrichment: finding the Copilot SKUs (`LicenseAssignment.Read.All` also works). |
  | `AdministrativeUnit.Read.All` | Enrichment: administrative-unit names. |

  Sign-in is by certificate. The app needs no Purview audit role; that applies
  to people signing in.

### Changed

- `-Finalize` refuses once an incremental load has been merged: it rebuilds from
  the backfill's staging table only, and would drop every day the loads added.
- `-Status` lists the latest incremental loads.

### Tests

- `Test-SqlIntegration.ps1` section 11 runs the real engine: a backfill of five
  days, finalized, then a load over four more with a day of lookback. Every
  record ends up present exactly once, the lookback day is counted as already
  loaded, a record removed to simulate late delivery is added back by the next
  load and nothing else is, merging with nothing waiting changes nothing, and
  finalize, an unfinished load and a load with a coverage gap are all refused.
- `Test-Orchestrator.ps1` section 2b covers the load range: the lookback, the
  whole-hour end, an explicit end, and nothing to load.

## [1.4.0] - 2026-09-24

Sessions and the weekly rollup in SQL, licence history that carries its
detail, and a planner that sizes windows from what it actually loads.

### Added

- **Inferred sessions and the Saturday-Friday weekly rollup, in SQL.** A port
  of the session script that read the Purview CSV export (v5.7.5).
  `sql/Create-CopilotSessionSchema.sql` and `sql/Create-CopilotSessionProcedure.sql`
  add `audit.usp_BuildCopilotSessions`, which rebuilds `audit.CopilotSession`
  (one row per session) and `audit.CopilotWeeklyRollup` (per week, user,
  primary app, category and licence) from `audit.RawLogFlattened` in one
  transaction. `audit.vCopilotSessionSummary` and `audit.vCopilotWeeklyRollup`
  carry the old CSVs' exact column names and formats.
  - The script's rules: a new session after 60 minutes idle or on a new
    calendar day in the reporting time zone; primary app and licence from the
    first prompt; weeks run Saturday to Friday, labeled by the Friday, week 1
    ending on the year's first Friday; a session counts in the week of its
    last prompt.
  - Two settings where the Graph data differs from the CSV. The script's
    'Copilot Chat' test matched the portal export's App label; the Graph data
    has host names, so `audit.SessionAppCategory` maps them (`Office`,
    `OfficeCopilotSearchAnswer`, `BizChat`, `Edge`) and is editable. And the
    script keyed sessions on app context, falling back to Location, skipping
    rows with neither: on a live tenant that skipped every Copilot Chat,
    Outlook and Teams row, 507 of 1,145. The procedure keys on the user by
    default; `@ContextFallback = 'Location'` reproduces the script exactly.
    `audit.CopilotSessionRun` logs each build's rule and every skipped row.
  - `@LicenceEventDatabase` (one or several, comma-separated) sets each
    session's licence flag to the licence held when it began, from the
    licence-event history, rather than today's. On the live tenant this
    changed the flag on 65 of 240 sessions.
  - 240 sessions and 128 weekly groups from 1,145 records in 0.7 s.
- `tools/Export-CopilotSessionCsv.ps1` writes `copilot_session_summary.csv` and
  `weekly_rollup.csv` from those views, quoted and UTF-8 as before, streamed
  from SQL and renamed into place when complete. `-Build` rebuilds first.
- `audit.vLicenseSkuChange` diffs each licence change's old and new
  `AssignedLicense` lists into one row per SKU added or removed, which is the
  question the licence-event feature exists to answer: when was this user
  given Copilot, and when was it taken away.
- **Division** in `audit.UserProfile`, from Entra's `employeeOrgData.division`,
  and in the session outputs. Existing databases are altered in place.
### Fixed
- **Windows now grow on a fresh run when the service reports no record count.**
  The planner learned density only from `approximateReturnedRecordCount` on the
  search status, and a live tenant returned none for any search, Copilot or
  Entra. Density stayed unknown, every window was planned at
  `InitialWindowHours`, and a 180-day licence-event backfill submitted one search
  per day, heading for the submission budget. The 1.2.0 empty-window fix looked
  verified live only because that run had been restarted: a resume reads the last
  loaded window's `RowsLoaded`, which a fresh run never did. A loaded window now
  feeds its actual row count back to the planner whenever the status carried no
  approximate count. The write happens on a SQL writer task, so it is volatile.

- **Licence changes now carry their detail: most of them arrive chunked.**
  1.3.0 assumed a detail-free `Change user license` had an `Update user`
  sibling holding the licence lists. On a live tenant (1,042 directory records
  over 180 days) that was not the shape: 400 of 422 `Change user license`
  records had no detail, and none was recovered by pairing. When a change is
  too large for one record - anyone with a few SKUs, because `AssignedPlan`
  lists every service plan - Entra splits it across up to seven records, each
  with empty `ModifiedProperties` and an `additionalDetails` of
  `{"id","seq","b"}`. The `b` fragments, joined in `seq` order, are one JSON
  document whose `targetUpdatedProperties` holds the change. 775 of the 1,042
  records were fragments.
  - `audit.usp_ShredLicenseEvents` keeps the fragments in a new
    `audit.LicenseEventChunk` table (a group can span shredder batches),
    reassembles every complete group after the batches, and files its
    properties against the `seq = 1` record with `Source = 'chunks'`. A group
    missing a fragment is reported and kept for a later run, never parsed from
    a partial document. On the live data: 152 of 152 groups, 760 properties.
  - Fragments are 10,000 characters, so they are read with
    `OPENJSON ... WITH (... NVARCHAR(MAX))`: `JSON_VALUE` returns NULL past
    4,000.
- **`audit.vLicenseChange` returns licence changes only.** It returned every
  directory event - 998 of its 1,042 rows had no licence detail, most of them
  `Update user` events for things like Authenticator devices. It now returns
  one row per licence property per change: each chunk group once, on its
  `seq = 1` record; every licence property rather than `TOP (1)`; and the
  `Update user` that Entra raises alongside each licence change, with the same
  detail and `InterSystemsId`, folded into the `Change user license`. Failed
  assignments (`MethodExecutionResult` only) are no longer reported as
  changes. The live tenant's 1,042 rows become 98 changes. Pairing is kept as a
  fallback and never borrows from the record's own chunk group.
- **`audit.vLicenseLifecycle` counts a change once.** It counted every
  fragment, so one user showed 24 licence changes rather than 4. It also
  matches `Add user` and `Delete user` exactly, because the service's operation
  filter for `Add user` returns `Add user sponsor` too, which is not an account
  being created.


### Tests

- `mock_graph.py` gains `report_approx_count` (default on) to withhold
  `approximateReturnedRecordCount`. `Test-Engine.ps1` section G runs a sparse
  30-day tenant without it: 30 one-day searches before the fix, 16 after, with
  windows reaching 168 h.
- `Test-SqlIntegration.ps1` section 10 puts fixture rows on each session rule's
  edge (59 and 60 minutes, midnight, a Saturday, a row with no context and
  one with no user) and checks sessions, weeks and the run log under both the
  default and the script's rule, plus the licence held at each session's start.
  Section 8 checks Division.
- `Test-SqlIntegration.ps1` section 9b reproduces the live shapes: a change
  chunked into three fragments inserted out of order, its chunked
  `Update user` twin, an Authenticator update, a failed assignment, a group
  missing a fragment and an `Add user sponsor`. Section 9's pairing assertion
  now expects every licence property from the pair, not one.
- The suite runs against a local instance with Windows authentication
  (`SQLIT_INTEGRATED=1`), and its `GO` splitter handles CRLF, so it passes
  from a Windows checkout rather than only on the Linux CI runner.

## [1.3.0] - 2026-09-24

### Added

- **Licence lifecycle from the audit log, not from the directory.** Microsoft
  Graph reports only the *current* licence assignment, so "when was this user
  given Copilot" is answerable and "when was it taken away" is not. The
  unified audit log carries both, as Entra directory events, for 180 days.
  Two new scripts read them:
  - `sql/Create-LicenseEventSchema.sql` — `audit.LicenseEvent` and
    `audit.LicenseEventProperty` for the shredded events, `audit.vLicenseChange`
    for one row per licence change, and `audit.vLicenseLifecycle` for one row
    per user with the provisioning and revocation dates.
  - `sql/Create-LicenseEventProcedure.sql` — `audit.usp_ShredLicenseEvents`,
    batched and MERGE-based like the flatten procedure, so it is safe to run
    incrementally.
- Collect the source records by adding the operations to a backfill run:
  `-Operations 'Change user license','Add user','Delete user','Update user'`.
  `-Operations` was already a passthrough to the API's `operationFilters`; no
  engine change was needed.
- Two details that cost real debugging time, handled in the shredder rather
  than left to whoever queries the tables. Entra writes the same operation
  both with and without a trailing period (`Change user license.`), which is
  normalised away. And a `Change user license` record often carries no licence
  detail at all — its detail sits on a sibling record written in the same
  transaction, so the shredder pairs records on `InterSystemsId` and marks the
  borrowed rows `FromPairedRecord = 1` rather than silently merging them.
- Target resolution prefers the UPN on the event itself and falls back to the
  paired record's, so a rename between the event and the report does not lose
  the user.

### Tests

- `tests/Test-SqlIntegration.ps1` gains section 9: the trailing-period
  normalisation, the licence property on both carrying records, the
  detail-free record picking up its licences from its pair, the new licence
  value being readable, and `vLicenseLifecycle` reporting both provisioning
  and revocation for one user.

## [1.2.0] - 2026-09-24

### Added

- **Directory enrichment**, so adoption can be measured rather than only
  counted. `tools/Update-CopilotAuditEnrichment.ps1` reads Microsoft Graph and
  writes only to its own lookup tables, on its own schedule, and cannot touch
  the audit archive:
  - `audit.CopilotLicense` — who holds a Copilot licence, which SKU, since when
    (`assignedPlans[].assignedDateTime`) and its capability status.
  - `audit.AdministrativeUnit` — administrative unit id to display name, which
    is what makes the GUIDs in `audit.CopilotAudit.AdministrativeUnits` readable.
  - `audit.UserProfile` — department, job title, office, city, country, usage
    location, member or guest, account enabled, manager and creation date.
  - `audit.vCopilotAdoption` — licensed users against actual usage, including
    `NeverUsed` and `DaysToFirstUse`. The shelfware view.
  - `audit.vCopilotUsageByDepartment` — usage per department, day and app.
- It looks up only the users that appear in `audit.CopilotInteraction` rather
  than the whole directory; `-AllLicensedUsers` adds licence holders who have
  never interacted, which the shelfware report needs. `-SkipProfiles` limits it
  to licences and units. App-only sign-in is supported with
  `-ClientId` and `-CertificateThumbprint`, so it can run unattended.
- Two limits are recorded rather than papered over. Graph gives the date the
  *current* licence assignment began, so "licensed since March" is answerable
  and "was this user licensed last March" is not. And audit records outlive
  directory objects, so a departed user is stored with
  `DirectoryStatus = 'NotFound'` and `IsCopilotLic` left NULL — "not known",
  which is a different claim from "unlicensed" and avoids understating
  licensed usage.

### Fixed

- **An empty search window no longer shrinks the next one back to a day.** The
  planner treated a window that returned no records the same as having no
  measurement yet, so every empty window reset the next to
  `InitialWindowHours`. On a sparse tenant, and across every day past the
  180-day retention horizon, a 365-day run submitted one search per day and
  hit the 150-per-24h budget part-way through, pausing for up to a day. An
  empty window now widens the next one, still at most doubling per step and
  capped at `MaxWindowHours`. On a live tenant the windows went
  24 → 48 → 96 → 168 h, so a year needs about 75 searches rather than 365.
- The warning about ranges longer than the 180-day retention printed a literal
  `{0:N0}` instead of the day count.
- **`-ConnectionString` never worked, in any release up to 1.1.1.** It threw
  `Keyword not supported: 'ConnectionString'` before anything ran.
  `SqlConnectionStringBuilder` is a `DbConnectionStringBuilder`, so PowerShell
  routes an assignment to `.ConnectionString` through its keyword indexer
  rather than the CLR property, and the indexer rejects that name. The
  constructor overload is the only form that works. The parameter is optional
  and no test exercised the branch, which is why it survived three releases;
  `Test-Orchestrator` now covers both branches of `New-SqlConnectionString`.

### Changed

- `audit.CopilotLicense.IsCopilotLic` is nullable. It shipped as `BIT NOT NULL`
  from before there was a third answer to record. Existing databases are
  altered in place by `sql/Create-CopilotEnrichmentSchema.sql`.
## [1.1.1] - 2026-09-23

### Changed

- **`audit.usp_FlattenCopilotAudit` is about 8x faster.** Measured on the
  integration suite: 168,000 records in 52 s rather than 413 s, so roughly
  3,200 records/s rather than 407. A 180-day 50M-record backfill goes from about
  34 hours to about 4.

  It used to read twenty-odd fields with twenty-odd `JSON_VALUE` and `OPENJSON`
  calls, and each of those parses the whole document. Each batch now parses in
  stages and keeps the results: one `OPENJSON` over the document for the
  top-level scalars and the `CopilotEventData` fragment, a second over that
  fragment for its scalars and the nested arrays, and `AccessedResources`
  exploded once into a temp table. Everything after that, including the
  `DISTINCT` lists `STRING_AGG` cannot express directly, is ordinary relational
  aggregation over rows that are already parsed.

  Temp tables rather than CTEs on purpose: SQL Server does not materialise a
  CTE, so referencing one repeatedly re-runs the `OPENJSON` underneath it.

  Output is unchanged. The one visible difference is ordering within the
  semicolon-separated lists: the resource name, location and blocked-URL lists
  now share a single ordering, so the Nth entry of each refers to the same
  resource, which the previous per-subquery orderings did not guarantee.

## [1.1.0] - 2026-09-23

### Added

- **Offline module support, for servers with no PowerShell Gallery access.**
  `Invoke-CopilotAuditBackfill.ps1` now puts a `Modules` folder sitting beside it
  at the front of `PSModulePath` at startup. Nothing is installed on the server
  and nothing is written outside the tool's folder; when the folder is absent,
  module resolution is unchanged.
- `tools/Save-CopilotAuditModules.ps1` builds that folder on any machine with
  gallery access: it pins `Microsoft.Graph.Authentication` 2.40.0, verifies the
  saved copy resolves with `PSModulePath` pointing at the bundle alone (so a
  copy already installed on the build machine cannot mask a broken bundle), and
  writes `MODULES-MANIFEST.csv` with a SHA-256 for every file.
- Releases now also carry `copilot-audit-backfill-<version>-offline-win-x64.zip`
  and its checksum, built on a Windows runner by running that same script. It
  includes `NOTICE-BUNDLED-MODULES.txt` recording what is bundled, its version,
  its source and its licence.

### Changed

- The "`Connect-MgGraph` not found" error now points at the offline bundle when
  no `Modules` folder is present, and says the bundle looks incomplete when one is.

`Microsoft.Graph.Authentication` is the only external module; everything else the
tool uses, including `System.Data.SqlClient`, ships inside PowerShell 7.

## [1.0.0] - 2026-09-23

First release.

### Backfill pipeline

- Pulls `CopilotInteraction` audit records for any date range from the Microsoft
  Purview Audit Search Graph API into SQL Server. Audit searches, page downloads
  and SQL loading run concurrently, with no CSV files in between.
- **Adaptive windowing.** Each audit search is sized from observed record density
  toward `-TargetRecordsPerWindow` (default 600,000), well inside the service's
  ~1,000,000-record-per-search cap. A search the service reports as over the cap
  (`isRecordCountLimitExceeded`) is split *before* anything is downloaded; where
  that flag is unavailable, a capped result is detected by row count instead.
- **Stays inside the published limits.** Caps itself at 150 search submissions per
  rolling 24 h against the tenant-wide ~200 (`-MaxSubmissionsPer24h`, counted
  across restarts), 8 searches in flight against the ~50 allowed, and honours
  `Retry-After` on every 429.
- **Adaptive download concurrency.** Starts at 4 streams, adds one after a run of
  clean pages, halves on a 429 and pauses every stream for `Retry-After` (AIMD).
- **Parallel bulk loading.** `SqlBulkCopy` with `TABLOCK` into a heap staging
  table, so several writers take bulk-update locks and load concurrently with
  minimal logging.
- **Resumable.** Every window's state lives in `audit.CopilotBackfillWindow`, so
  Ctrl+C, a crash or a reboot costs only the windows in flight. Searches that
  already completed server-side are reused rather than resubmitted. A window
  re-downloaded after an interruption gets a new attempt number, and finalize
  keeps only each window's final attempt, so a partial load never double-counts.
- **Token handling.** Silent refresh through the Graph SDK, and a clean stop if a
  Conditional Access policy forces a re-sign-in that nobody answers.
- **Compressed at the source.** Each record's JSON is gzipped to the exact bytes
  SQL Server's `COMPRESS()` produces for `NVARCHAR`, so
  `CAST(DECOMPRESS(AuditDataGz) AS NVARCHAR(MAX))` reads it back. Microsoft's
  documented sample records compress 2.4x–7.2x.
- The engine is C# compiled in memory at start — no binaries are shipped.

### SQL

- `sql/Create-CopilotAuditSchema.sql` — the control tables and the heap staging
  table. Idempotent; run automatically on every start.
- `sql/Finalize-CopilotAudit.sql` — refuses to run unless every window is loaded
  with no gaps, then builds `audit.CopilotAudit` (clustered columnstore, boundary
  duplicates removed), the slim `audit.CopilotInteraction` reporting table,
  `audit.vCopilotDailyUsage`, and `audit.vCopilotAuditRecord` in the Purview
  export's column shape. Re-runnable.
- `sql/Create-CopilotFlattenedSchema.sql` — `audit.RawLogFlattened`, one row per
  record with `CopilotEventData` shredded into columns, plus the optional
  `audit.CopilotLicense` lookup that fills `IsCopilotLic`.
- `sql/Create-CopilotFlattenProcedure.sql` — `audit.usp_FlattenCopilotAudit`.
  Shreds accessed resources and their locations, actions, sensitivity labels,
  plugins, contexts, agents, models, and the `JailbreakDetected` and
  `XPIADetected` security flags. Batched and MERGE-based, so it is safe to run
  incrementally on a schedule.
- `sql/Create-CopilotPurgeProcedure.sql` — `audit.usp_PurgeCopilotAuditJson`.
  Retention for the compressed JSON, which is what costs the disk: by default it
  clears `AuditDataGz` past the horizon and leaves the reporting and flattened
  rows intact; `@DeleteRows = 1` removes the records instead. `@WhatIf` defaults
  to 1 and only reports.

### Tests

- `tests/Test-Engine.ps1` — the engine end to end against `tests/mock_graph.py`,
  a mock of the Audit Search API: adaptive windowing, cap detection and splits, a
  server-side search failure, page 429s under a concurrency ceiling, random 503s,
  token rotation, transient SQL failures, a hard stop mid-run and a resume. Proves
  every record lands exactly once in the finalized set.
- `tests/Test-Orchestrator.ps1` — the PowerShell orchestrator's own logic,
  including a real `PipelineStoppedException` in a separate runspace.
- `tests/Test-SqlIntegration.ps1` — the real `SqlWindowStore`, `SqlBatchSink` and
  every SQL script against a real SQL Server: creates the database at
  compatibility level 160, backfills 8 days through the engine, stops and resumes
  it, finalizes, and checks row counts, duplicates, `ISJSON` on every decompressed
  payload, the flattened columns and both purge modes. Also proves finalize is
  re-runnable and that it refuses a range that is not fully loaded.

### CI

- `.github/workflows/ci.yml` — the engine and orchestrator suites on
  windows-latest and ubuntu-latest, PSScriptAnalyzer (failing on errors, reporting
  warnings), and the SQL integration suite against a SQL Server 2022 service
  container.
- `.github/workflows/release.yml` — runs every suite, then publishes the release
  archive and its SHA-256 checksum on a `v*` tag.

[2.4.3]: https://github.com/JosephSaad/copilot-audit-backfill/compare/v2.4.2...v2.4.3
[2.4.2]: https://github.com/JosephSaad/copilot-audit-backfill/compare/v2.4.0...v2.4.2
[2.4.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v2.4.0
[2.3.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v2.3.0
[2.2.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v2.2.0
[2.1.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v2.1.0
[2.0.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v2.0.0
[1.6.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.6.0
[1.5.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.5.0
[1.4.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.4.0
[1.3.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.3.0
[1.2.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.2.0
[1.1.1]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.1.1
[1.1.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.1.0
[1.0.0]: https://github.com/JosephSaad/copilot-audit-backfill/releases/tag/v1.0.0
