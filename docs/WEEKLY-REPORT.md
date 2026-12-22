# The weekly Copilot report

An email every Tuesday morning with one table and two charts, and an Excel workbook attached, for the week that ended the Friday before. It runs on the job server with no one present. Part of the release from 3.1.2; for 3.1.1 it was an add-on with the same files (`copilot-weekly-report-3.1.1.zip`). On upgrade from the add-on, replace only `tools\Send-CopilotWeeklyReport.ps1` with 3.1.2's: the add-on's copy sends its emails without the charts in Windows PowerShell 5.1.

## What it sends

**The table**: eight figures for the week (Saturday 00:00 to Friday 23:59:59.9999), in two columns (3.1.3):

| | With a license | Without a license |
|---|---|---|
| **Who** | Use made by someone who held a Copilot license at the time of that use | Use made without one (and use the license records could not place) |
| **People given Copilot** | The members of the license group (`CopilotLicenseGroup`): enabled accounts only, or every member, as set on the dashboard. Group members, not license holders | The members of the Chat group (`CopilotChatGroup`), the same way |
| **Active users** | People who used Copilot with a license in the week: with an account enabled today only, or everyone, as set on the dashboard | The same, without a license |
| **Interactions** | Interactions made with a license: one for each Copilot audit record, a prompt and its answer, whoever made it. Not sessions, not people | The same, without a license |
| **Security flags** | One per flag, in interactions made with a license: jailbreak attempts, plus prompt injections in content Copilot read, plus files a Purview policy blocked (an outcome other than None in the record's PolicyDetails). An interaction can carry more than one flag, and each counts. A file that only failed to load is not counted | The same, without a license |

**The email's words are the glossary's (4.0.0).** Each row and column is a term of the dashboard's glossary (`docs\glossary.json`), and the workbook's *Notes* sheet starts each figure's note with the term's meaning. The heading is *Copilot use and security*. The words before 4.0.0, old to new: *Copilot Chat and M365 Copilot: Adoption and Security* to *Copilot use and security*; *M365 Copilot* to *With a license*; *Copilot Chat* to *Without a license*; *Number of Users Enabled* to *People given Copilot*; *Active Users* to *Active users*; *Number of actions taken* to *Interactions*; *Security Alerts* to *Security flags*; in the charts, users enabled, users active and actions taken to people given Copilot, active users and interactions, the left axis *People* and the right *Interactions*. A week kept when it was emailed in the earlier words is shown in them on the dashboard's Weekly report, as it went: only weeks sent from 4.0.0 use the new ones.

**One link to what the words mean (4.0.0).** When the dashboard's address is set (Admin › Email, *The dashboard's address, for links*: `DashboardUrl` in `dash.Setting`), the email ends with one line, *What these words mean*, linking to `<address>/weekly-report#terms`: the dashboard's Weekly report with its *Terms on this page* open. Without the address, the email has no link.

**The email is kept short (3.9.15):** the week, the table, one line under it, the two charts, a line pointing to the workbook, and the link to what the words mean when the dashboard's address is set. The one line says who the two people rows count and that interactions and flags count all use; it adds which column's people given Copilot is an estimate, or was not counted, in a week where that is so. If the workbook cannot be written, the email goes without that last line and the week's notes go to the log. Until 3.9.15 a box of warnings, a table of definitions and several notes stood there. How each figure is counted is now on the workbook's *Notes* sheet, and here.

**Disabled accounts and people who have left are counted differently in each row** (3.1.3). By default:

| Row | Disabled accounts and leavers |
|---|---|
| People given Copilot | Not counted |
| Active users | Not counted: it counts people, and only accounts enabled today |
| Interactions | Counted: every interaction of the week stays, so it does not drop when someone leaves |
| Security flags | Counted, the same way |

So interactions can include use by people who are not among the active users. Set to count everyone (below), the two people rows count them too, and the line under the table says so.

**Counting everyone, disabled accounts included,** is one switch for both people rows: Admin › Alerts and digests › *Weekly Copilot report*, *People given Copilot and Active users count*: *Accounts enabled today only* (the default) or *Everyone, disabled accounts and people who left included*. With everyone, People given Copilot counts every member of the groups and Active users everyone who used Copilot in the week. The panel also shows each group's latest count: all members, enabled and disabled. The nightly load keeps both counts, so the setting changes every week of the next report, the trend's included. Interactions and Security flags count every interaction either way. For one run only, `Send-CopilotWeeklyReport.ps1 -IncludeDisabled` (or its other name, `-IncludeDisabledUsers`) counts everyone (with `-Preview` to look first), and `bi.usp_WeeklyCopilotReport @GroupCount = 'Enabled'` or `'All'` does the same in SQL; the setting is `WeeklyReportGroupCount` in `dash.Setting`.

**People given Copilot comes from two AD groups**, named on the dashboard (Admin › Directory quality › *Where users and groups are read from*, with the users' AD domain), or in `copilot-audit.settings.psd1` (never in code); the dashboard's wins where both are set:

```powershell
    CopilotLicenseGroup = 'CORP\Copilot-M365-License'
    CopilotChatGroup    = 'CORP\Copilot-Chat'
```

**To check a count against AD**, from any machine with the ActiveDirectory module, name the users' domain with `-Server` on every command: the job server or the dashboard can be in another domain, and without it the commands ask that one. The enabled members of the license group, nested groups included:

```powershell
$chkDomain = 'users.contoso.com'
$chkGroup  = 'Copilot-M365-License'
$chkDn     = (Get-ADGroup -Identity $chkGroup -Server $chkDomain).DistinguishedName
$chkFilter = "(memberOf:1.2.840.113556.1.4.1941:=$chkDn)"
$chkUsers  = Get-ADUser -LDAPFilter $chkFilter -Server $chkDomain -ResultSetSize $null
($chkUsers | Where-Object Enabled).Count
```

Every member, disabled included, is `$chkUsers.Count`. The filter finds members through nested groups, as the nightly load does; `Get-ADGroupMember -Recursive` stops at 5,000 members by default, which a Copilot Chat group passes. The report's count for a day is the same, taken by the nightly load, which reads AD over LDAP from the same domain.

Each night the AD load (`tools\Export-UsersWithHierarchy-ToSql.ps1`) reads both groups' members, nested groups included, and records each group's count and how many of those accounts are enabled (`audit.ReportGroupDay`). A week takes the count from the last night the load ran in it; the load early on a Saturday closes the week that ended on the Friday. **Weeks before the groups were first counted** (3.1.3): AD keeps no history of a group's members, so People given Copilot with a license is estimated for those weeks from the people holding a Microsoft 365 Copilot license on the week's last day, which the license group gives (enabled accounts only, or every holder, as the setting says). The line under the table says so when the reported week is one, the workbook's *Notes* sheet says how many of the weeks shown are estimated, and its *Weekly* sheet says for each week whether the figure is from the AD group or estimated from licenses. Without a license there is no such history, so People given Copilot without a license stays blank for those weeks and the chart leaves a gap. A week after the first count with no count (a night the load did not run) is not estimated: it shows blank.

**Active users who are not among the people given Copilot** are counted on the workbook's *Notes* sheet: people who used Copilot with a license and were not found among the members of the license group, or without a license and not among the Chat group's. A large number usually means the two sides name people differently (a sign-in in the audit log that is not the account's UPN in AD), not that people lost a license: check a few of the names before drawing a conclusion.

**The columns split by license, not by group.** Each interaction counts where the license stood that day, so the two columns add up to all use, past weeks do not change when someone moves group, and nobody is counted twice. Someone licensed part-way through a week can be in both columns' Active users.

**Two charts**, one point per week for the 13 weeks ending with the reported one (about 90 days, `Weeks` in the settings): *Without a license: people given Copilot, active users, interactions* and *With a license: people given Copilot, active users, interactions*. People given Copilot and active users are lines on the left axis (*People*); interactions is the shaded area on the right axis (*Interactions*). Each week is labeled by the Saturday it starts.

**The workbook** (`Copilot weekly report <week ending>.xlsx`): *Summary* has the table, the same one line and both charts as native Excel charts that can be edited; *Weekly* has every week's figures, both columns and security flags included, and where each week's people given Copilot with a license comes from; *Notes* says how each figure is counted, with the two groups, and what is estimated or not counted that week.

**In their words** (3.1.6; not sent from 3.9.14): success stories are no longer offered, so the report quotes none, the workbook has no *Stories* sheet and no curators' reminder goes. Until 3.9.14: up to three success stories, as people wrote them on the dashboard (menu: *Success stories*), approved and ticked for the report by a curator (the Stories role). Each names the person only where they agreed and privacy mode is off; otherwise "a colleague in" their department, or "a colleague" where it is smaller than the minimum group size. The workbook's *Stories* sheet lists every approved story to date, with when each was sent. A report sent marks its stories sent and clears their ticks, so each goes out once unless a curator ticks it again; a preview (`-Preview`) or a test (`-To`) quotes them and marks nothing. Without a ticked story, the email has no such part. `StoriesPerReport` (dashboard setting, 3) sets how many; 0 leaves them out.

**No amounts of money (3.9.15).** Until 3.9.14 the email also had a line with the money saved and found, and one with this month's AI bill in Azure. The dashboard has both for those who may open them: Leadership › Costs and savings, and Leadership › AI spend across Azure. The dashboard setting `WeeklyReportSavings`, which turned those lines off, no longer does anything.

**Days are in the reporting time zone** (`audit.ReportingTimeZone()`, the dashboard's), the same days `bi.Calendar` and every report use.

**The figures come from the Copilot database and AD**, not the Microsoft 365 admin center, so they differ from its reports, which count activity their own way.

**The dashboard shows the same email** (3.9.19): its *Weekly report* section shows any week as this email shows it, with the same table, line, notice, charts, notes and workbook cells, from the copy each send keeps (below). A week emailed before 3.9.19 has no copy until it is taken from its kept workbook (*Upgrading to 3.9.19*); until then, and for a week never sent, the page works the week out from today's data and says it may differ from the email.

## When it sends

The task runs every hour. Each run checks whether the last complete week is due: on or after Tuesday 08:00 in the reporting time zone (`SendDay`, `SendTime`) and not yet sent. When it is:

1. **It waits for the data.** Purview can deliver a record hours after the event, and the nightly run reloads the last 48 hours. The week is taken as complete once the data reaches the Monday after it. Until then the run waits, for up to `MaxWaitHours` (24) after the send time; after that it sends, with one line at the top saying the last days may be low.
2. **It sends once.** Each week sent is recorded in `audit.WeeklyReportSend`. A week already sent is not sent again. Right after the send is recorded, the figures it was made from (the procedure's three result sets, the weeks in the charts and who the people rows counted) are kept in `audit.WeeklyReportSnapshot`, so the dashboard's **Weekly report** section shows that week as it was emailed (DASHBOARD.md). With them go the words the email said: the line under the table, the notice above it when the data was not complete, the workbook's *Notes* rows and the stories it quoted (from 3.9.19). A send by hand keeps them too, and `-Force` replaces them; a preview and a send with `-To` keep nothing. A copy that cannot be kept is a warning in the log, and the week stays sent.
3. **It tries again on failure.** A send the relay refuses is recorded as *Failed* and tried on the next hourly run, up to `MaxAttempts` (8) times.
4. **It catches up.** If the server was down on Tuesday, the first run after it comes back sends the week.
5. **It reminded the curators** (3.1.6; not from 3.9.14, when success stories stopped being offered). The day before the send day, from the send time, one email a week goes to `StoriesReminderTo` (dashboard setting; empty: none) when success stories wait for review or none is ticked for the report.

## What it needs

- **The job server**, with release 3.1.1 installed and its nightly task running.
- **Windows PowerShell 5.1** (`powershell.exe`, part of Windows) with .NET Framework 4.x. The charts in the email are drawn with the .NET Framework's chart library, which PowerShell 7 does not have. The rest of the release keeps running in PowerShell 7.
- **ImportExcel** in the release's `Modules` folder, as `tools\Save-CopilotAuditModules.ps1` puts it there (from 2.5.7). Without it the email goes without the workbook, and the log says so.
- **Email set up in the dashboard** (Admin › Email, see DASHBOARD.md) and working: *Send a test* there succeeds. The job server must reach that server too (the web server sent the test). From 3.1.3 the report sends through that same server, with its port, security, user name and password, certificate check, From and Reply-To, read from the Copilot database (`dash.Setting`, and the password through `dash.usp_GetSecret`). Nothing about the mail server is in the report's settings or stored on the job server, and a change in Admin › Email applies to the next report. Two of the dashboard's choices cannot be used by the report, which says so: TLS from the first byte (*Implicit*, port 465), and Exchange Online with OAuth. Choose *StartTls* (port 587 or 25), or Exchange Online with a password. With *Auto* on another port, the report requires STARTTLS.
- **The nightly task's account** (it already reads and writes the Copilot database). It needs, in the Copilot database, to execute `bi.usp_WeeklyCopilotReport` and to write `audit.WeeklyReportSend` and `audit.WeeklyReportSnapshot`; `db_owner`, which the installer gives it, covers them. The dashboard's account reads both tables and runs the procedure (`CopilotInsightsApp`, granted by `Install-CopilotAudit.ps1 -Dashboard`), for the Weekly report section.

## Installing it

On the job server, as an administrator, from the folder the scripts are in (the one with `Invoke-CopilotPipeline.ps1`, for example `D:\CopilotAudit`).

**1. The files.** From 3.1.2 they come with the release, in the folders they run from: `sql\Create-WeeklyReport.sql`, `tools\Send-CopilotWeeklyReport.ps1`, `tools\Register-CopilotWeeklyReport.ps1` and `CopilotWeeklyReport.settings.example.psd1`. On 3.1.1, copy them in from `copilot-weekly-report-3.1.1.zip` (or split them out of `copilot-weekly-report-3.1.1-bundle.txt`), to the same folders. If Windows marks the files as downloaded, unblock them:

```powershell
Get-ChildItem -Recurse -Filter *Weekly* | Unblock-File
```

**2. The table and the procedure.** From 3.1.2 `Install-CopilotAudit.ps1` creates them, with every other object. On 3.1.1, or to create them alone, run the script as someone with `db_owner` in the Copilot database (the account that installed the release):

```powershell
sqlcmd -S SQLPROD01 -d CopilotAudit -E -b -i .\sql\Create-WeeklyReport.sql
```

Use your SQL Server name. It is safe to run again.

**3. Fill in the settings.**

```powershell
Copy-Item .\CopilotWeeklyReport.settings.example.psd1 .\CopilotWeeklyReport.settings.psd1
```

```powershell
notepad .\CopilotWeeklyReport.settings.psd1
```

Set `To` (and `Cc`, `Bcc` if wanted). The mail server and the From address come from Admin › Email, and the database from `copilot-audit.settings.psd1`, so `SqlServer` and `Database` can stay empty. From 3.1.3 the report no longer reads `SmtpServer`, `SmtpPort`, `SmtpUseSsl`, `SmtpUseDefaultCredentials` or `From`; a settings file from 3.1.2 that still has them works, and the log says they can be deleted.

**4. Preview it.** This sends nothing and records nothing:

```powershell
powershell.exe -NoProfile -File .\tools\Send-CopilotWeeklyReport.ps1 -Preview
```

Open the files it names, under `reports\preview`: the `.html` is the email as it will look, with the two `.png` charts beside it, and the `.xlsx` is the workbook. To preview another week, add `-WeekEnding 2026-10-09` (a Friday).

**5. Send a test to yourself.** This goes only to the address given and is not recorded, so Tuesday's send still goes:

```powershell
powershell.exe -NoProfile -File .\tools\Send-CopilotWeeklyReport.ps1 -To you@contoso.com
```

**6. Schedule it.** Elevated:

```powershell
powershell.exe -NoProfile -File .\tools\Register-CopilotWeeklyReport.ps1
```

The task, *Copilot audit - weekly report*, runs every hour as the nightly task's account. For another account, add `-ServiceAccount 'CORP\gmsa-copilot$'` (a gMSA) or `-ServiceAccountCredential (Get-Credential)`.

**7. Check it after the first Tuesday.**

```sql
SELECT WeekEnding, Status, Attempts, SentUtc, Recipients, DataComplete, Detail
FROM audit.WeeklyReportSend ORDER BY WeekEnding DESC;
```

The log is `logs\weekly-report.log`; each sent week's email, charts and workbook are kept under `reports\<week ending>` (`KeepCopies`).

## Upgrading to 3.9.19: the weeks already emailed

Before 3.9.19 a send kept nothing for the dashboard, so the weeks already emailed have no copy, and the Weekly report would work them out from today's data. Each of those sends left its workbook under `reports\<week ending>\` on the job server (`KeepCopies`, on by default). Once, on the job server, after the release is installed and the new `Send-CopilotWeeklyReport.ps1` is in `tools\`, as the account that runs the task (or any account that may write the Copilot database):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Send-CopilotWeeklyReport.ps1 -ImportKept
```

It sends nothing. Only the scheduled send's copy is the email of record: the Tuesday run of the task (`-Scheduled`), not a test with `-To`, a `-Force` resend or another run by hand that week, which before 3.9.19 wrote the same `reports\<week>\` folder again. For each week folder it finds the scheduled send in `logs\weekly-report.log` (the first `Week ending <week>: sent to <the recorded recipients>.` line, at or after the send time; without the log, the time `audit.WeeklyReportSend` recorded, for a week tried once), and takes the folder's files only when they were written in the 30 minutes before that send and not after. From those files it keeps the email itself (its `.html`, with the two chart images put in it) and, when the workbook is laid out as 3.9.15 and later write it, the figures and the words the page shows; a workbook from an earlier release keeps only the email, which the page shows as it went, in a frame. It reads how the week counted the people rows from their words, and records it. It never writes over a copy. It prints one line a week and a total, and writes them to `logs\weekly-report.log`.

**Files intact** (no test or resend wrote the folder after the scheduled send):

```
2026-12-21 09:00:01 INFO  2026-12-04: kept as emailed, the figures and the email itself, from D:\CopilotAudit\reports\2026-12-04.
2026-12-21 09:00:01 INFO  2026-12-11: kept as emailed, the figures and the email itself, from D:\CopilotAudit\reports\2026-12-11.
2026-12-21 09:00:02 INFO  2026-12-18: kept as emailed, the figures and the email itself, from D:\CopilotAudit\reports\2026-12-18.
2026-12-21 09:00:02 INFO  Kept 3 emailed weeks; 0 not.
```

A week sent by an earlier release reads `kept as emailed, the email itself (its workbook: its Summary sheet gives the week in an earlier layout, so its figures cannot be read back), from ...`.

**Files written again by a test or a resend** that week:

```
2026-12-21 09:00:02 WARN  2026-12-18: not kept, its workbook was written at 2026-12-16 14:10:05 UTC, not by the scheduled send at 2026-12-15 14:07:31 UTC (from the log): a test with -To or a resend that week wrote it again; its email was written at ... The week stays worked out from today's data. To keep it, save the scheduled email from a mailbox that received it as an .eml file (the new Outlook and Outlook on the web save or download a message as .eml; the classic Outlook saves .msg, which is not read) and run -ImportKept -Email <file.eml>.
```

Then save that Tuesday email from a mailbox on its list as an `.eml` file, copy it to the job server, and:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\Send-CopilotWeeklyReport.ps1 -ImportKept -Email 'C:\Temp\Copilot weekly report 2026-12-18.eml'
```

```
2026-12-21 09:05:10 INFO  2026-12-18: kept as emailed, the email itself, from C:\Temp\Copilot weekly report 2026-12-18.eml.
2026-12-21 09:05:10 INFO  Kept 1 emailed week; 0 not.
```

It reads the message with nothing but .NET (its HTML part, its charts by Content-ID put in it) and takes it only when its subject names the week, it is from the weekly report's sender (Admin › Email), it went to no one outside the recipients the scheduled send recorded, and its Date is the scheduled send's (from two minutes before its log line to that line). A test or a resend is refused: `Not kept from <file>: it went to <address>, whom the scheduled send did not address: a test.`, `... it says it was sent at <time>, not at the scheduled send at <time> (from the log): another send of that week.`, or, for a message from 3.9.19 on, `... it is a test send of that week (its X-Copilot-Weekly-Run header), not the scheduled one.` Anything else is refused too: `... its subject (<subject>) is not the weekly email's.`

Other lines: `<week>: not kept, a copy of this week is already kept.` (run again: nothing changes); `<week>: not kept, no send of this week is recorded (<folder>).`; `<week>: not kept, its send was run by hand, not by the scheduled task (<folder>).`; `No copy of an emailed week in <folder>: nothing to keep.` (`KeepCopies` was off, or the folder is elsewhere). `-Workbook <file or folder>, ...` takes those instead of `reports\`. Then open a week on the dashboard: it says *As emailed on* its day and shows what was sent. A week with nothing kept stays worked out from today's data, and says it may differ from the email.

The workbook holds the table, the line (Summary), every week of the charts (Weekly) and the notes (Notes), but not the email's charts, its notices or its look, so a week is kept with its email too, and a week whose workbook cannot be read back is kept as its email alone.

**From 3.9.19 on**, only the scheduled send keeps the week's copy (its figures and the email itself) and writes `reports\<week>\`; it never writes over a copy. A test with `-To` writes `reports\<week>\test-<yyyyMMdd-HHmmss>\` and is not recorded; a `-Force` resend writes `reports\<week>\resend-<yyyyMMdd-HHmmss>\` and records only when it went again (`ResentUtc`), leaving the week's send, its recipients and its copy as they were; another run by hand writes `reports\<week>\manual-<yyyyMMdd-HHmmss>\` and is recorded as not the scheduled one; `-Preview` writes `reports\preview\`. Each send records how it counted the people rows (`GroupCount`: a send with `-IncludeDisabled` is `All`), and the dashboard works out a week with no copy the way the emails were last sent, whatever the setting says. Each email carries an `X-Copilot-Weekly-Run` header naming the run that sent it.

## Running it by hand

| To | Run |
|---|---|
| Send last week now, if not yet sent | `powershell.exe -NoProfile -File .\tools\Send-CopilotWeeklyReport.ps1` |
| Send a week again | `... -WeekEnding 2026-10-09 -Force` |
| See a week without sending | `... -WeekEnding 2026-10-09 -Preview` |
| Send to one address only | `... -To you@contoso.com` |
| Stop the weekly email | `powershell.exe -NoProfile -File .\tools\Register-CopilotWeeklyReport.ps1 -Unregister` |

The figures alone, in SQL Server Management Studio:

```sql
EXEC bi.usp_WeeklyCopilotReport;                              -- the last complete week
EXEC bi.usp_WeeklyCopilotReport @WeekEnding = '2026-10-09';   -- a given week (a Friday)
```

It returns the week (dates, the first day of data, the last day with data and whether the data is complete), the table, and the weeks for the charts.

## When it does not work

| The log says | It means | Do |
|---|---|---|
| `No settings file at ...` | Step 3 was not done | Copy and fill in the settings |
| `Could not find stored procedure 'bi.usp_WeeklyCopilotReport'` | Step 2 was not done | Run `Install-CopilotAudit.ps1`, or `Create-WeeklyReport.sql` alone |
| `Charts not drawn ...` | The chart library could not load: the script ran in PowerShell 7, or .NET Framework 4.x is missing | Run it with `powershell.exe`; the task does |
| `Charts not drawn ... Cannot convert value "7/25" to type "System.Double"` | The 3.1.1 add-on's copy of the script | Replace `tools\Send-CopilotWeeklyReport.ps1` with 3.1.2's |
| `Workbook not written ...` | ImportExcel is not in `Modules` | `tools\Save-CopilotAuditModules.ps1` on a machine with gallery access, then copy `Modules` over |
| `Email is off in the dashboard` | Admin › Email is set to off | Set it up there; *Send a test* first |
| `has no dashboard settings` | The Copilot database was installed without `-Dashboard` | `Install-CopilotAudit.ps1 -Dashboard`, then Admin › Email |
| `changed after the password was stored` | The server, port, security, certificate check or user name in Admin › Email changed since the password was typed | Type the password again in Admin › Email |
| `TLS from the first byte` or `OAuth` | Admin › Email uses a setting the report cannot | *StartTls* (587 or 25), or Exchange Online with a password |
| `The remote certificate is invalid` | The server's certificate does not match its name or is not trusted on the job server | Trust its issuer on the job server, or tick *Accept any server certificate* in Admin › Email if the dashboard needs it too |
| `the email was not sent: ... 5.7.1 ...`, `535` or `Connection refused` | The server refused the job server, the user name or password, or the port is wrong | *Send a test* in Admin › Email; ask the mail team to allow the job server |
| `data reaches ..., not yet the Monday after the week. Waiting` | The nightly run has not loaded the days after the week | Nothing, unless it lasts: check the nightly run on Admin › Health |
| `-WeekEnding must be a Friday` | The date given is not a Friday | Give the Friday the week ends on |

## Uninstalling

```powershell
powershell.exe -NoProfile -File .\tools\Register-CopilotWeeklyReport.ps1 -Unregister
```

```sql
DROP PROCEDURE IF EXISTS bi.usp_WeeklyCopilotReport;
DROP TABLE IF EXISTS audit.WeeklyReportSend;
DROP TABLE IF EXISTS audit.WeeklyReportSnapshot;
```
