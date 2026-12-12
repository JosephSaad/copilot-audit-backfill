# Copilot audit backfill → SQL Server

*The pipeline behind Copilot Insights, the ledger of AI use, cost and control, kept in your own SQL Server.*

Pulls every `CopilotInteraction` audit record for a date range out of Microsoft Purview and into SQL Server, using the Purview Audit Search Graph API. Downloads and SQL loading run in parallel with no CSV files in between, it stays inside Microsoft's published Audit Search API limits, and it resumes after any interruption.

```
Purview audit searches ──► parallel page downloads ──► bounded queue ──► parallel SqlBulkCopy
 (sized to the record cap,   (adaptive concurrency,                    (heap + TABLOCK,
  within the daily budget)    honors Retry-After)                      bulk-update locks)
                        state for every window: audit.CopilotBackfillWindow
```

PowerShell 7 drives it; the pipeline engine is C# compiled in memory at start, so there are no binaries to ship or trust. State lives in SQL, so stopping and restarting is always safe.

**[RUNBOOK.md](RUNBOOK.md) is the full documentation** — limits, tuning, troubleshooting, and what the finalized tables contain. **[docs/DEPLOYMENT.md](docs/DEPLOYMENT.md)** walks through a new install step by step, from the app registration to the nightly job, the Power BI model and its Copilot agent. **[docs/SCHEMA.md](docs/SCHEMA.md)** lists every table and view, column by column, and the script that creates it. **[docs/REPORTING.md](docs/REPORTING.md)** is for a team building its own reports on the databases, in Grafana or any SQL tool: what to read, how to join it and how the figures are defined, in about ten pages, with **[docs/REPORTING-REFERENCE.md](docs/REPORTING-REFERENCE.md)** behind it (the full reference, with every column and the scripts' text, is attached to each release). **[docs/DASHBOARD.md](docs/DASHBOARD.md)** covers the Copilot Insights web dashboard. This README is the short version.

## Prerequisites

**Retention.** Microsoft keeps Copilot audit records for **180 days**. Audit (Premium)'s one-year default covers only Entra, Exchange, OneDrive and SharePoint. Ask for 180 days unless a custom audit retention policy already covered Copilot — those policies are not retroactive. Check with `Get-UnifiedAuditLogRetentionPolicy` before planning a longer run.

**The sign-in account needs both of these** — one without the other returns 403:

| Requirement | Where |
|---|---|
| `AuditLogsQuery.Read.All` delegated permission, admin-consented for *Microsoft Graph Command Line Tools* (or your own app, passed with `-ClientId`) | Entra admin center → Enterprise applications |
| **Audit Reader** or **Audit Manager** role | Purview portal → Roles and scopes |

**The machine that runs it:**

- PowerShell **7.2+** (7.4 recommended). Windows PowerShell 5.1 will not run the loader; the one script that needs 5.1 is the dashboard's IIS installer. Both install side by side: [DEPLOYMENT.md](docs/DEPLOYMENT.md#which-powershell-runs-what) says which runs what.
- `Install-Module Microsoft.Graph.Authentication -Scope CurrentUser` — the only module needed. On a server with no gallery access, see [Servers without gallery access](#servers-without-gallery-access).
- Outbound HTTPS to `login.microsoftonline.com` and `graph.microsoft.com`.
- An interactive desktop session for the browser sign-in, or `-AuthMode DeviceCode` to sign in from another device.

**SQL Server:**

- SQL Server **2017+** (2016+ for loading alone). Database compatibility level **130+**.
- `db_owner`, or `db_ddladmin` + `db_datareader` + `db_datawriter`.
- **Plan ~1.5 KB per record in staging, about 75 GB per 50M records.** Each record's JSON is gzip-compressed before it reaches SQL.
- Put the database in **SIMPLE** or **BULK_LOGGED** recovery for the load so the parallel bulk inserts are minimally logged.

## Quick start

**A production job server** takes two commands. Run the first in an elevated PowerShell 7 window, as a SQL Server sysadmin; you sign in once as an admin who can grant consent:

```powershell
.\tools\Install-CopilotJobServer.ps1 -SqlServer SQLPROD01 -ServiceAccount 'CORP\gmsa-copilot$' `
    -TargetDomain users.contoso.com -TenantId contoso.onmicrosoft.com -RegisterApp
.\Invoke-CopilotPipeline.ps1 -History
```

The first command does the setup:

- the certificate, the gMSA's access to its private key, and its *Log on as a batch job* right;
- both databases and every SQL object;
- the app registration, with its three permissions, their admin consent and the certificate;
- a settings file, and the nightly task.

The second loads 180 days of history and builds everything. From then on, the task runs `Invoke-CopilotPipeline.ps1` every night. [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) walks through it step by step, with the alternatives for when a DBA or an identity team does their part separately.

**Trying it interactively,** signed in as yourself: smoke-test one day into a scratch database first, and compare the row count against the same day searched in the Purview portal:

```powershell
.\Invoke-CopilotAuditBackfill.ps1 -SqlServer SQLDEV01 -Database CopilotAuditTest `
    -TenantId contoso.onmicrosoft.com `
    -StartDate (Get-Date).ToUniversalTime().Date.AddDays(-2) `
    -EndDate   (Get-Date).ToUniversalTime().Date.AddDays(-1) -Finalize
```

Then the full run:

```powershell
.\Invoke-CopilotAuditBackfill.ps1 -SqlServer SQLPROD01 -Database CopilotAudit `
    -TenantId contoso.onmicrosoft.com `
    -StartDate (Get-Date).ToUniversalTime().Date.AddDays(-180) -Finalize
```

A browser opens for sign-in. Every 30 seconds it prints a progress line:

```
 34% covered | windows 12 loaded, 8 searching, 5 downloading | 7 streams | 6,210 rows/s | 7,412,000 rows in SQL | 429s 2 | ETA 1h48m
```

**Ctrl+C, a crash or a reboot:** run the same command again. The dates are remembered in SQL, so a resume does not need them, and searches that already finished server-side are reused rather than resubmitted. Add `-Status` from another window to check progress.

## Keeping it current

The backfill covers one fixed range. Once it is finalized, run `-Incremental` on a schedule to keep the tables current:

```powershell
.\Invoke-CopilotAuditBackfill.ps1 -SqlServer SQLPROD01 -Database CopilotAudit -Incremental `
    -TenantId contoso.onmicrosoft.com -ClientId <app-id> -CertificateThumbprint <thumbprint>
```

Each run loads from where the data ends up to the start of the current hour, and appends the new records to `audit.CopilotAudit` and `audit.CopilotInteraction` without rebuilding them. It also re-searches the 48 hours before that (`-LookbackHours`), because Purview can deliver a record hours after the event; records already loaded are counted and skipped, never duplicated. It then refreshes whichever derived tables are installed: the flattened table, license events, sessions and the `bi` schema, each from the load's start rather than from scratch (`-SessionLicenseDatabase` passes the license history through). A daily run costs 2–4 of the tenant's ~200 searches per 24 hours.

`-CertificateThumbprint` signs in as an app, so Task Scheduler can run it with nobody present. Without it, the run signs in interactively as before. A run that stops part-way resumes its load next time, and a run that fails exits non-zero. See [RUNBOOK.md](RUNBOOK.md#5b-keeping-it-current) for the app registration and the scheduled task.

**App registration permissions.** One app can run everything. Three Microsoft Graph **application** permissions, admin-consented, all read-only:

| Permission | Needed for |
|---|---|
| `AuditLogsQuery.Read.All` | The backfill and `-Incremental` loads: Copilot records and license events. Enough on its own if you don't run the license tool. |
| `User.Read.All` | License tool: each user's assigned licenses and plans, and `-AllLicensedUsers`. |
| `LicenseAssignment.Read.All` | License tool: the tenant's SKUs, to find the Copilot ones. |

Plus a certificate credential. User attributes - title, department, division, office, manager, the org chain - come from on-premises Active Directory instead (see [Adoption reporting](#adoption-reporting)), which needs no Graph permission at all. An app needs no Purview audit role; that applies to people signing in. RUNBOOK section 5b lists the Graph calls behind each permission.

## Importing Purview CSV exports

Audit log exports from the Purview portal can go into the same tables, instead of the Graph backfill or alongside it. Point the importer at a folder:

```powershell
.\tools\Import-CopilotAuditCsv.ps1 -Path D:\PurviewExports -SqlServer SQLPROD01 -Database CopilotAudit `
    -SessionLicenseDatabase CopilotLicenseEvents
```

- **Overlaps are expected.** Exports may cover overlapping ranges and repeat each other; one row per `RecordId` is kept, and a record already loaded - by the backfill, `-Incremental` or an earlier import - wins.
- **Run it again as the folder grows.** A file already imported (same SHA-256) is skipped.
- **Nothing is loaded broken.** Rows whose `AuditData` is not JSON (a file opened and saved in Excel cuts it at 32,767 characters), or that have no record ID or time, are listed in `audit.CopilotCsvReject` with their line number. Rows of another operation are counted and left out.
- **Everything downstream is unchanged.** Records land as the Graph path stores them, and the importer then refreshes the flattened table, sessions and `bi` from the earliest record it added.

**Starting from CSV files alone.** Pass `-CoveredThroughUtc`, the end of the search range the exports were made for. The import records it as the database's range, so `-Incremental` continues from there. The Graph API keeps 180 days only: if the exports end earlier than that, the days in between cannot be filled. The files are read by the importer, not by SQL Server, and it runs on PowerShell 7.2+. RUNBOOK section 5e has the details.

## Servers without gallery access

`Microsoft.Graph.Authentication` is the only external module the loader needs — everything else it uses, including `System.Data.SqlClient`, ships inside PowerShell 7. The agent workbook's import also needs `ImportExcel` and, for SharePoint Online, `PnP.PowerShell`. Install them from the PowerShell Gallery, or from a feed of your own that mirrors it, for the account the nightly task runs as. On a locked-down server, put them next to the script instead of installing them.

On any machine that **can** reach the gallery (Windows x64 is the closest match to the usual target):

```powershell
.\tools\Save-CopilotAuditModules.ps1
```

That pins a known-good version, saves it into a `Modules` folder beside the script, checks the saved copy resolves with `PSModulePath` pointing at it alone, and writes `Modules\MODULES-MANIFEST.csv` with a SHA-256 for every file. Copy the whole tool folder — `Modules` included — to the server and run it as normal.

`Invoke-CopilotAuditBackfill.ps1` puts that folder at the front of `PSModulePath` at startup, so nothing is installed on the server and nothing is written outside the folder. When the folder is absent, module resolution is unchanged.

From 2.6.5 a release carries no third-party modules: the `...-offline-win-x64.zip` that bundled them is gone. Get them as above, or from your own feed.

## What you get

| Object | What it is |
|---|---|
| `audit.CopilotAudit` | Every record once: final attempt per window, boundary duplicates removed. Clustered columnstore, full JSON kept compressed in `AuditDataGz`. |
| `audit.vCopilotAuditRecord` | The same records in the **Purview export's shape**, with `AuditData` decompressed. SQL written against the portal CSV import can point here. |
| `audit.CopilotInteraction` | Slim reporting table: activity date, user, app host, model, prompt and resource counts, web grounding. |
| `audit.vCopilotDailyUsage` | Interactions, active users, prompts and web-grounded interactions per day per app. Ready for Power BI. |
| `audit.RawLogFlattened` | One row per record with `CopilotEventData` shredded into columns — accessed resources and their locations, sensitivity labels, plugins, jailbreak and prompt-injection flags — and every other field of the record that carries information in its own typed column (2.2.0). |
| `audit.RawLogAccessedResource`, `audit.RawLogContext` | One row per element of the record's `AccessedResources` and `Contexts` arrays: type, site, label, policy outcome, blocked, prompt injection (2.2.0). |
| `audit.vCopilotAdoption` | Licensed users against actual usage, with `NeverUsed` and `DaysToFirstUse`. Needs the enrichment step below. |
| `audit.vCopilotUsageByDepartment` | Usage per department, day and app. Needs the enrichment step below. |
| `bi.*` | A star schema for a Power BI semantic model: interaction, session and license facts with integer keys, and their dimensions. See [Power BI: the `bi` schema](#power-bi-the-bi-schema). |
| `audit.CopilotSession` / `audit.CopilotWeeklyRollup` | Inferred sessions (60 minutes idle or a new day ends one) and their Saturday-Friday weekly rollup. `EXEC audit.usp_BuildCopilotSessions` rebuilds them all; `@SinceUtc` only the days from then on, which is what `-Incremental` does. `tools/Export-CopilotSessionCsv.ps1` writes them as the old `copilot_session_summary.csv` and `weekly_rollup.csv`. |

`-Finalize` (or `-FinalizeOnly` later) refuses to run unless the whole range is loaded with no gaps.

> **Before repointing existing views at `vCopilotAuditRecord`**, take one record from the smoke test and diff its `AuditData` against the same record in a portal CSV export. This pipeline reads the Graph API's `auditData`; it has not been verified against a live tenant that the JSON is byte-for-byte identical to the portal export's.

### Flattening and retention

The nightly `-Incremental` run flattens each load, and `Install-CopilotAudit.ps1` flattens everything the first time (and again after an upgrade that adds columns). By hand, and for retention:

```powershell
$m = '.\tools\Invoke-CopilotMaintenance.ps1'
& $m -SqlServer SQL01 -Task Reflatten                                  # every record again, then sessions, bi and the dashboard
& $m -SqlServer SQL01 -Task PurgeJson -RetainDays 180                  # reports what it would clear
& $m -SqlServer SQL01 -Task PurgeJson -RetainDays 180 -Apply           # clear the JSON, keep the rows
& $m -SqlServer SQL01 -Task PurgeJson -RetainDays 365 -DeleteRows -Apply   # remove the records
```

The JSON is what costs the disk, so the default mode clears `AuditDataGz` past the horizon and leaves the reporting and flattened tables intact. A re-flatten skips records whose JSON is gone, so it never blanks what was shredded while the JSON existed.

**What the flattening keeps (2.2.0).** Every field of the Copilot audit record that carries information, as a typed column named after its JSON path (`CopilotEventData.LicenseType` is `CopilotEventData_LicenseType`); identifiers that are always GUIDs are stored as `uniqueidentifier`. The small arrays are JSON text, NULL when empty; `AccessedResources` and `Contexts` get a row per element. Seventeen fields that a 19-million-record production profile shows never vary, or are always empty (`Operation`, `RecordType`, `Workload`, `CopilotLogVersion` and the like), are not stored per row: `audit.RawLogRecordShape` counts their combinations, and the flatten reports if one of them ever takes a second value. `OrganizationId` stays on every row, so one database can hold more than one tenant. A resource counts as blocked when its `Status` failed or a Purview policy outcome other than *None* applied; before 2.2.0 the policy outcome, which records carry as JSON text inside the JSON, was not read.

`audit.vCopilotAuditRecord` exposes `AssociatedAdminUnitsNames` to match the portal export's column list, but it is **always NULL**: the Graph `auditLogRecord` resource carries a single `administrativeUnits` collection of IDs with no display names. Resolve them from Entra if you need them.

Note that audit records do not contain prompt or response text. That needs the Copilot interaction export API or eDiscovery.

## Adoption reporting

The audit records say what happened, not who was entitled to it or where they sit in the organization. Two tools fill that in, each from the one place that knows it:

**Who holds a Copilot license - from Microsoft Graph.**

```powershell
.\tools\Update-CopilotAuditEnrichment.ps1 -SqlServer SQLPROD01 -Database CopilotAudit `
    -TenantId contoso.onmicrosoft.com -AllLicensedUsers
```

Writes only `audit.CopilotLicense`: the Copilot SKU, since when, and whether the user still exists in Entra. Only the users in the audit data are looked up; `-AllLicensedUsers` adds license holders who have never interacted, which is what the shelfware report needs. Needs `User.Read.All` and `LicenseAssignment.Read.All`, and signs in app-only with `-ClientId` and `-CertificateThumbprint` for unattended runs. Afterwards, re-run `audit.usp_FlattenCopilotAudit` to carry `IsCopilotLic` through to the flattened table.

**Where they sit - from on-premises Active Directory.**

```powershell
.\tools\Export-UsersWithHierarchy-ToSql.ps1 -TargetDomain corp.example.com `
    -SqlServer SQLPROD01 -Database CopilotAudit
```

Reads every user in a trusted domain in one paged search and replaces `audit.UserDirectory` in one transaction: display name, mail, employee type, title, department, division, office, city, country, company, manager, whether they manage anyone, whether the account is enabled, and the management chain (`Mgr1` the top down to `Mgr<OrgDepth>`, the direct manager). Every account is loaded, enabled or not - a user who has left still has interactions to attribute. Sessions, the `bi` schema and the adoption views all read it.

It binds to AD as the identity running it, over the trust, and needs **no Graph permission**. It runs on Windows PowerShell 5.1 or PowerShell 7, with nothing to install. The audit data is joined on the UPN, so after loading it reports how many audit users it matched - by UPN, and by mail for the rest. A low match means AD's UPNs are not the names users sign in to Microsoft 365 with.

```sql
-- Licensed, never used: usually the number that pays for the rollout
SELECT UserPrincipalName, Department, LicensedSinceUtc
FROM audit.vCopilotAdoption WHERE NeverUsed = 1
ORDER BY LicensedSinceUtc;
```

Two limits are recorded rather than guessed at. Graph gives the date the **current** license assignment began, so "licensed since March" is answerable but "was this user licensed last March" is not — a license granted and later removed leaves no trace. And audit records outlive directory objects, so a departed user is stored as `DirectoryStatus = 'NotFound'` with `IsCopilotLic` NULL: *not known*, which is a different claim from *unlicensed*.

## Power BI: the `bi` schema

A star schema for a Power BI semantic model. The audit tables are shaped for loading and auditing; a model over tens of millions of interactions wants narrow facts with integer keys and small dimensions. `Install-CopilotAudit.ps1` installs it and builds it the first time there is data:

```powershell
.\Install-CopilotAudit.ps1 -SqlServer SQL01 -LicenseEventDatabases CopilotLicenseEvents,CopilotLicenseLive
```

From then on each `-Incremental` run refreshes it after the other derived tables (`-SessionLicenseDatabase` is passed through as `@LicenseEventDatabase`). The model imports the views, which leave out the lineage columns:

| View | One row per | Keys |
|---|---|---|
| `bi.Interactions` | Copilot interaction | Date, User, App, Agent, Model, LicenseStatus, LicenseType, SensitivityLabel |
| `bi.AccessedResources` | resource an interaction read | Date, User, App, ResourceType, ResourceAction, Site, SensitivityLabel |
| `bi.Sessions` | inferred session | Date, User, App (the first prompt's), LicenseStatus |
| `bi.LicenseChanges` | SKU added (+1) or removed (−1) | Date, User, Sku |
| `bi.LicensedDays` | user holding a Copilot license at the end of a day | Date, User |
| `bi.Calendar` | date, with the rollup's Saturday–Friday week | `DateKey` |
| `bi.AgentEvents` | Copilot Studio authoring event (2.3.0) | Date, User (the maker) |
| `bi.Users`, `bi.Apps`, `bi.Agents`, `bi.Models`, `bi.Skus`, `bi.LicenseStatuses`, `bi.LicenseTypes`, `bi.SensitivityLabels`, `bi.ResourceTypes`, `bi.ResourceActions`, `bi.Sites` | dimension rows | `UserKey`, `AppKey`, and the rest |
| With the dashboard: `bi.OrgSecurity`, `bi.UseCases`, `bi.JobFamilies`, `bi.EventMarkers`, `bi.LicensePool`, `bi.ValueNames`, `bi.DepartmentWeek` | who may see whom, use cases, job families, events, the license pool, value names, department weeks with small groups hidden (2.3.0) | `UserKey`, `UseCaseKey`, `DateKey` |

- **Relationships:** each fact's `DateKey`, `UserKey`, `AppKey` and so on to the dimension of the same key, one-to-many, single direction. Mark `bi.Calendar` as the date table.
- **Incremental refresh:** on `bi.Interactions` and `bi.AccessedResources`, filter `ActivityHour` between `RangeStart` and `RangeEnd`. It is local time truncated to the hour, so it has ~8,760 values a year and costs almost nothing in memory. The other facts are small enough to refresh whole.
- **License at the time of use** is on the facts (`LicenseStatusKey`): *Licensed*, *Not licensed*, or *Unknown* when there is neither license history nor enrichment for the user. `bi.Users.CopilotLicenseToday` is today's license, which is a different question. `LicenseTypeKey` is what the record itself reports (`CopilotEventData.LicenseType`, such as Premium or Starter), from 2.2.0.
- **Left out on purpose:** RecordId, ThreadId, ConversationId, app context, whole resource URLs and the JSON. Each is close to one value per row and would cost more memory than the rest of the model together. Resources are in the model by type and site (`bi.AccessedResources`, `bi.Sites`); the rest stays in `audit.RawLogFlattened` and `audit.RawLogAccessedResource` for a DirectQuery drill-through table if you need one.
- **Keys are stable** across refreshes and rebuilds, so partitions refreshed on different days stay consistent.

**A ready-made model** ships in `powerbi/CopilotInsights` (2.3.0): a Power BI project over every view here and the dashboard's, with the relationships, measures (adoption, Premium use, rankings by general, free and Premium use, sessions, licenses, agents), descriptions and an *Organization* row-level-security role from the org chart. It has been opened and refreshed in Power BI Desktop against the demo database, where its figures matched the dashboard's. [DEPLOYMENT.md, step 15](docs/DEPLOYMENT.md#step-15-open-the-ready-made-model) sets it up. Some of its measures:

```dax
Interactions = COUNTROWS ( Interactions )
Prompts = SUM ( Interactions[PromptCount] )
Active users = DISTINCTCOUNT ( Interactions[UserKey] )
// The period's last day the data covers, the same for every row and the total.
Period end = CALCULATE ( MAX ( Calendar[Date] ), KEEPFILTERS ( Calendar[IsLoaded] = TRUE () ) )
Licensed users =
    VAR EndDate = [Period end]
    RETURN CALCULATE ( DISTINCTCOUNT ( LicensedDays[UserKey] ), Calendar[Date] = EndDate )
// Used it with a license in the period, and still hold one at its end: always part of
// [Licensed users], so adoption can't pass 100% when licenses are removed mid-period.
Active licensed users =
    VAR EndDate = [Period end]
    VAR HeldAtEnd = CALCULATETABLE ( VALUES ( LicensedDays[UserKey] ), Calendar[Date] = EndDate )
    RETURN CALCULATE ( [Active users], LicenseStatuses[LicenseStatus] = "Licensed",
                       KEEPFILTERS ( TREATAS ( HeldAtEnd, Interactions[UserKey] ) ) )
Adoption % = DIVIDE ( [Active licensed users], [Licensed users] )
Premium share = DIVIDE ( CALCULATE ( [Interactions], Interactions[PremiumUse] = TRUE () ), [Interactions] )
```

`@SinceUtc` (the load's start, from `-Incremental`) rebuilds only the interactions from then on; `NULL` rebuilds them all. Run a full rebuild, and a full refresh of the model, after changing the reporting time zone (a partial refresh in a different zone is refused), after license history arrives for a period already built, or after purging flattened rows. Refresh the model fully, too, after an app's category changes: the `bi` refresh sets Premium use again on all of that app's past interactions, older than the model's incremental window.

## Copilot Insights dashboard

A web dashboard over the same database, for people who will never open Power BI: an ASP.NET Core 10 site in IIS on Windows Server 2022+, with Windows sign-in or, from 2.8.0, sign-in through Microsoft Entra ID ([docs/ENTRA-SIGN-IN.md](docs/ENTRA-SIGN-IN.md)). It works with the web servers in one domain and the users in another.

- **Who sees what.** The top of the organization and their direct reports see everything, as does anyone granted *Company-wide access*; every other manager sees the people under them, at any depth; everyone else sees their own use. The scope comes from the AD manager chain and is enforced on every query.
- **Every day:** a daily brief for executives (the week in AI against the week before, what AI costs and returns, this month's AI bill against its budgets, what changed since yesterday and what to act on, also by email), and My agents for agent builders (who uses their agents, whether they come back, what they cost in Copilot Credits). Each section has a color of its own, in the light and dark themes.
- **The whole AI bill (3.4.0):** with the Foundry load, every AI service's cost as Azure bills it, actual and amortized, at a subscription, billing account or EA scope, against the budgets and the month's forecast (Leadership › AI spend across Azure).
- **Pages by persona:** Leadership (including use cases and a printable board pack), Adoption (including a department leaderboard), Licensing (including the license pool, chargeback and a ranking by general, free and Premium use), Security (with triage of flagged interactions, and guests), Compliance (with one person's record for data-subject requests), Agents (with Copilot Studio build and publish activity), Enablement, Governance, Forecasting (with budget and renewal, rollout waves and license action outcomes), Regions, People (with job families) and App owners. Forecasting turns forecasts into priced recommendations: upgrade proven Copilot Chat users, train light users and revoke licenses whose Premium features go unused. Lists of named people need that persona's role, and stay inside the viewer's scope. The dashboard can be limited to the top levels of the organization.
- **Periods** of 7, 14, 30, 90, 180 or 365 days; every list paged in SQL (50 rows, search, sort) and exportable to CSV; groups under five people folded together; every chart label shown whole.
- **Read-only towards Microsoft 365:** it changes nothing there; what it writes (its own tables, email, a webhook, extract files, downloads) is listed in [DASHBOARD.md](docs/DASHBOARD.md).
- **Operations:** email through Exchange Online or any SMTP server; alerts (pipeline, stale data, the app certificate, security signals, drops and spikes, the license pool, new agents) by email, to Teams or ServiceNow by webhook, and to the Windows event log; scheduled and manager digests; scheduled CSV extracts; a read-only data API; privacy mode and retention.
- **Admin module:** access and roles (to people, AD groups and Entra groups, a persona role across the whole organization or not), access profiles granted to groups as one, directory quality, email, alerts and digests, targets and assumptions, reference data and value names, classifications and events, extracts, training records, pipeline health, and the audit log of every view, refusal, export and change.
- **Several tenants:** one dashboard over each tenant's own databases, with a tenant switcher and a group overview.

```powershell
.\dashboard\Install-CopilotInsights.ps1 -PackagePath .\CopilotInsights -SqlServer SQL01 -Database CopilotAudit `
    -AdminPrincipal 'CONTOSO\Copilot-Insights-Admins' -HostName insights.contoso.com -CertificateThumbprint <thumbprint> -GrantDatabaseAccess
```

`dash.usp_RefreshDashboard` keeps its org chart and daily rollups current: every `-Incremental` run and CSV import calls it after `bi`. **[docs/DASHBOARD.md](docs/DASHBOARD.md)** has every page, the security model, the install and how the first administrator gets in; `dashboard/demo/New-InsightsDemo.ps1` builds a 5,000-person demo company to try it on.

### Governance Workbench (3.0.0)

The dashboard can also serve the Governance Workbench, the record of who owns, funds and approved each Copilot workload: requests and approvals routed by a RACI matrix, a registry of funding owners, workloads, envelopes and services, Copilot seats per line of business with their monthly chargeback, consumption events, drift findings, recertification, exceptions and retirement, with an audit trail in ledger tables. It is optional and off until the site's settings name its database (`ConnectionStrings:Governance`); without it the dashboard is as before. It has its own database (`CopilotGovernance`, SQL Server 2022 or later) and a worker that runs as a Windows service. Its pages are under `/workbench`, with the dashboard's sign-in and three new roles in Admin › Access (Governance, GovernanceOperator, GovernanceAuditor), none of which opens usage data. Its code is in `governance/`. **[docs/OPERATIONS.md](docs/OPERATIONS.md#governance-workbench)** covers turning it on, the roles, the settings pages and the worker's jobs.

## Tests

```bash
pwsh -NoProfile -File tests/Test-Engine.ps1        # engine against a mock Graph service
pwsh -NoProfile -File tests/Test-Orchestrator.ps1  # the PowerShell orchestrator's own logic
pwsh -NoProfile -File tests/Test-Provisioning.ps1  # app registration, the pipeline's plan, the job-server settings
```

Both need `python3` on PATH and take a couple of minutes. They run the whole pipeline — adaptive windowing, cap detection and splits, page throttling, token rotation, transient SQL failures, a hard stop and a resume — against `tests/mock_graph.py`, and prove every record lands exactly once.

Those two use in-memory stand-ins for SQL. The third runs the real `SqlBulkCopy` path and every SQL script against a real SQL Server:

```bash
docker run -d --name sqlit -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<pw>' \
    -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
SQLIT_PASSWORD='<pw>' pwsh -NoProfile -File tests/Test-SqlIntegration.ps1
```

It creates a database, runs the DDL, backfills 8 days through the real engine, stops and resumes it, finalizes, flattens and purges, builds sessions, `bi` and the dashboard's rollups, and checks the results. It exits 2 and explains itself if `SQLIT_PASSWORD` is not set.

The dashboard's own tests (the security rules, paging, periods, exports and charts) need the .NET 10 SDK:

```bash
dotnet test dashboard/CopilotInsights.Tests
```

CI runs them all on every push, with PSScriptAnalyzer (`PSScriptAnalyzerSettings.psd1`), which fails the build on any warning.

Two more are run by hand before a release, since CI has no dashboard or installed database to point them at: the layout audit of every dashboard page and the generator for `docs/SCHEMA.md`. They are in `tools/dev`, with the release checklist ([tools/dev/README.md](tools/dev/README.md)). A third tool there, `Build-ReportingReference.ps1`, copies `docs/SCHEMA.md` and the scripts into the full reporting reference, which the release workflow attaches to each release (`tests/Test-ReportingReference.ps1` checks it can be made).

## Files

| File | Purpose |
|---|---|
| `Invoke-CopilotAuditBackfill.ps1` | The loader: a backfill or an `-Incremental` run. |
| `Install-CopilotAudit.ps1` | Creates the databases, installs every SQL object and builds what the data calls for. Safe to run again. |
| `Invoke-CopilotPipeline.ps1` | The nightly run, or the first load with `-History`, from the job server's settings. |
| `tools/Install-CopilotJobServer.ps1` | Sets up the job server: certificate, service account, databases, app registration, settings and the nightly task. |
| `tools/New-CopilotAuditApp.ps1` | Registers the Entra app: the three permissions, admin consent and the certificate. |
| `tools/Invoke-CopilotMaintenance.ps1` | Day-to-day tasks without SQL: status, rebuilds, roles, settings, names, retention. |
| `tools/Measure-CopilotNightly.ps1` | Where a nightly run's time went: each step, each stage inside the loads, and the statements that ran longest. Read-only. |
| `tools/Trace-CopilotNightly.sql` | For the database administrator: what the task is running now, and a recording of the night's statements. |
| `CopilotAuditEngine.cs` | The pipeline engine, compiled in memory at start. |
| `Import-CopilotAuditEngine.ps1` | Compiles the engine. |
| `sql/Create-CopilotAuditSchema.sql` | DDL, run automatically. Provided for DBA review. |
| `sql/Finalize-CopilotAudit.sql` | Dedupe, columnstore, reporting tables and the export-shaped view. |
| `sql/Create-CopilotLoadProcedure.sql` | `audit.usp_MergeCopilotLoad`, which appends each `-Incremental` load. Installed automatically. |
| `sql/Create-CopilotFlattenedSchema.sql` | The flattened table, plus the optional license lookup. |
| `sql/Create-CopilotFlattenProcedure.sql` | `audit.usp_FlattenCopilotAudit`. |
| `sql/Create-CopilotPurgeProcedure.sql` | `audit.usp_PurgeCopilotAuditJson`. |
| `sql/Create-CopilotEnrichmentSchema.sql` | The license and user directory tables, plus the adoption views. |
| `tools/Save-CopilotAuditModules.ps1` | Saves the PowerShell modules the scripts need into a `Modules` folder beside them, checking their signatures, for a server with no gallery access. |
| `tools/Import-CostCsv.ps1` | Loads the Fabric, flow, Power Platform and Copilot Credit exports Leadership › Costs and savings reads (2.6.6). |
| `tools/DropGuard.ps1` | The delete guard (2.6.5): each load that empties and refills a table refuses a new load that is more than its percentage smaller than the last. |
| `tools/RunLock.ps1` | Who holds the run lock (3.1.3): a run that finds the database in use names the session holding it, or the permission needed to see it. |
| `tools/Update-CopilotAuditEnrichment.ps1` | Copilot licenses, from Microsoft Graph. |
| `tools/Export-UsersWithHierarchy-ToSql.ps1` | The user directory and management chain, from on-premises AD, and the members of every AD group granted a role, for Power BI and Admin › Access. |
| `sql/Create-CopilotSessionSchema.sql` | Session, weekly rollup, app-category and run-log tables, and the CSV-shaped views. |
| `sql/Create-CopilotSessionProcedure.sql` | `audit.usp_BuildCopilotSessions`. |
| `tools/Export-CopilotSessionCsv.ps1` | Writes the session and weekly CSVs. |
| `sql/Create-CopilotBiSchema.sql` | The `bi` star schema's tables and the views a Power BI model imports. |
| `sql/Create-CopilotBiProcedure.sql` | `bi.usp_RefreshBi`, which fills it. |
| `tools/Import-CopilotAuditCsv.ps1` | Imports a folder of Purview audit log exports (CSV) into the same tables. |
| `tools/Import-AgentWorkbook.ps1` | Loads the agent workbook each night, from SharePoint Online (the newest in a library, as its own app) or a share: each sheet into its own table, then the agent inventory the agent reports, names and owners come from (2.5.5, 2.5.6). |
| `sql/Create-CopilotCsvImport.sql` | The CSV import's tables and `audit.usp_MergeCopilotCsv`. Run by the importer. |
| `sql/Create-CopilotDashboardSchema.sql` | The dashboard's `dash` schema: settings, roles, reference names, audit log, org chart and daily rollups. |
| `sql/Create-CopilotDashboardProcedure.sql` | `dash.usp_RefreshDashboard`, which rebuilds the org chart and rollups after `bi`. |
| `dashboard/CopilotInsights/` | The Copilot Insights web dashboard (ASP.NET Core 10, Razor Pages). |
| `dashboard/Install-CopilotInsights.ps1` | Installs or updates it on IIS, with Windows authentication and its database grants. |
| `dashboard/demo/` | A synthetic 5,000-person company to try the dashboard on, with its AI and automation spend (2.6.6). |
| `dashboard/CopilotInsights.Tests/` | The dashboard's unit tests. |
| `tools/Import-GitHubCopilotUsage.ps1` | Optional (2.6.2): GitHub Copilot's seats, daily use, each person's day and cost, for an enterprise or an organization, into four `audit.GitHubCopilot...` tables. The nightly run calls it when the settings name `GitHubEnterprise`. Setup: `docs/GITHUB-COPILOT-USAGE.md`. |
| `tools/Import-FoundryUsage.ps1` | Optional (2.6.2): Foundry and Azure OpenAI deployments, daily requests and tokens, and daily cost, for the subscriptions named, into three `audit.Foundry...` tables; from 3.3.0 their posture, and from 3.4.0 the whole AI bill (`audit.AiCostDay`, budgets, the forecast) at the scopes in `AiCostScopes`. The nightly run calls it when the settings name `FoundrySubscriptions`. Setup: `docs/FOUNDRY-USAGE.md`. |
| `tools/Import-GatewayTokenUsage.ps1` | Optional (3.5.0): the AI gateway's model tokens by day and business unit (API Management's token metric, from Application Insights) into `audit.GatewayTokenDay`, and its token limits into `audit.SpendLimitSource`; settings `GatewayServices`, `GatewayWorkspaceId`; docs/GATEWAY-LIMITS-AGENTS.md |
| `tools/Import-SpendLimits.ps1` | Optional (3.5.0): Microsoft 365 Copilot spending policies (Graph beta) and GitHub budgets into `audit.SpendLimitSource`; setting `SpendLimitSources`; read only |
| `tools/Invoke-AgentActions.ps1` | Optional (3.5.0), off by default: carries out the agent actions approved on AI apps and controls › Agent policies (quarantine, release, a new owner) through the Power Platform API, with an app of its own, and checks them the night after; never deletes; settings `AgentActions*`, and `AgentActionsEnabled` 1 in the dashboard |
| `tools/ExternalUsage.Common.ps1` | What those two share: writing a set of rows over the ones it replaces, and the run log `audit.ExternalUsageRun`. |
| `docs/GITHUB-COPILOT-USAGE.md`, `docs/FOUNDRY-USAGE.md` | One setup guide for each of those loaders: the values needed, a part to hand to the GitHub or Azure administrator, the steps on the job server, checks and troubleshooting (2.6.2). |
| `docs/SCHEMA.md` | Every table and view, column by column, and the script that creates each; the naming conventions; what each `bi` table and view is for and what uses it; and the compatibility promise (2.6.3). |
| `docs/SCRIPTS.md` | Every script in summary: what it does, who runs it and when (2.6.3). |
| `docs/BUILD-FROM-SOURCE.md` | Compiling the dashboard yourself after changing its source: the SDK, the packages from your own feed, building and installing (2.6.4). |
| `docs/REPORTING.md` | Reporting on the data with Grafana or another SQL tool, in brief: the `bi` views, access, the figures, the Grafana setup and queries to start from (2.5.9). |
| `docs/REPORTING.docx` | The brief reporting guide as a Word document, to hand to a team outside the repository (2.6.1). Each release attaches it again, with `REPORTING-REFERENCE.docx`, made from the Markdown by `tools/dev/schema/build_docx.py`. |
| `docs/REPORTING-REFERENCE.md` | The reference's guide: how the schema is created and filled, every reporting view column by column, each figure as SQL (2.5.9). Each release attaches it in full, with every table and view and the text of the scripts that create them (2.7.6). |
| `docs/DASHBOARD.md` | The dashboard: pages by persona, who sees what, install on IIS, the first administrator. |
| `docs/HOW-TO.md` | Everyday tasks in the dashboard, one at a time: finding a report, the period, a team, lists and downloads, a report by email, asking for access. The dashboard's Help shows it, and every other guide here, as articles, each to the people it is for. |
| `docs/WEEKLY-REPORT.md` | The weekly Copilot report (3.1.2): the Tuesday email with the week's table, two 13-week charts and an Excel workbook; what each figure counts, installing, running and fixing it. |
| `docs/DEPLOYMENT.md` | Step-by-step deployment: app registration, SQL Server, history load, directory and licenses, the nightly job, Power BI and Copilot. |
| `governance/` | The Governance Workbench (3.0.0): its database scripts, services, worker, test tools and tests. Its pages are in `dashboard/CopilotInsights/Pages/Workbench`. |
| `docs/GOVERNANCE-USER-GUIDE.md`, `docs/GOVERNANCE-RUNBOOK.md`, `docs/GOVERNANCE-DECISIONS.md`, `docs/GOVERNANCE-TEST-ENVIRONMENT.md` | The Governance Workbench: where each role starts, what to do when something fails, the decisions behind it, and running it on one PC (3.0.0). |
| `tests/` | Mock Graph service and the test suites. |
| `tools/dev/` | For building a release: the dashboard's layout audit, the `docs/SCHEMA.md` generator, the generator for the reporting reference's columns and script transcripts, and the release checklist. Not deployed. |
| `PSScriptAnalyzerSettings.psd1` | The analyzer rules CI applies, and why each excluded rule is excluded. |

## License

MIT — see [LICENSE](LICENSE).
