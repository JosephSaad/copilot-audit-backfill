# Governance Workbench: user guide

The Governance Workbench is part of Copilot Insights. Its pages are in the same site, under `/workbench`, in
the navigation's sections after the dashboard's: Ownership and approvals, Approval queues, Ownership registry,
and Governance operations; for a dashboard administrator its admin pages are under Admin, the gear at the top right (3.9.0), and for
anyone else who may open one (the Platform Owner, Steering) in the Workbench's own section. You sign in as you do for the dashboard. [DASHBOARD.md](DASHBOARD.md#governance-workbench-pages)
lists every page.

**Copilot seats only (3.6.0).** Unless an administrator has turned the whole Workbench back on (Admin › Settings ›
Seat management settings › *What the Workbench is used for*), the Workbench does one thing: it shows each line of business's Copilot
license holders and how they use Copilot. Its menu has one section, *Copilot Seat Management*; the journeys
below (requests, approvals, workloads, envelopes, recertification and the rest) are not offered, and their addresses
open Copilot seats. The LOB seat admin and FinOps sections below still apply; a line of business is active once it is
added, with its AD tracking group set on Seat groups. With seats only, what this guide calls Ownership registry ›
Copilot seats is Copilot Seat Management › Copilot seats, and Funding owners is Lines of business; Admin › Access
names the section and the roles the same way (3.9.0).

Everyone starts on **Start** (`/workbench/Start`), which shows only the journeys your roles allow, and
**My work** (`/workbench/MyWork`), which lists your open tasks by due time. Every decision happens in the
Workbench, never by replying to an email or a Teams message. Each field has an (i) icon that says why it is
asked.

**Two kinds of access.** Which sections you see comes from your grants in the dashboard's Admin › Access:
nothing for the pages everyone has, **Governance** for the central teams' pages, **GovernanceOperator** for
operators, **GovernanceAuditor** for auditors, **Admin** for the settings. What you may do on a page (decide,
record, see one line of business) comes from your role in the Workbench: a central role given on Workbench
settings › Workbench roles, or a role for one line of business given on its funding owner's page. Your
Workbench roles shows yours. To name someone who is not in a picker's list yet, use *Or search everyone in Active Directory* under it: anyone in the organization's directory can be found and chosen. A page you may not open says *This page is not available to you* and who grants
it.

## Employee (requester, maker, developer)

- **Start here:** Start › *Use an approved Copilot service* for Copilot Chat or Cowork, or *Build or
  register an agent* for something new.
- **You do:** answer the questions, name a sponsor and an estimate, fix what comes back if a request is
  returned, upload test evidence when asked.
- **Never here:** choose a billing route or change billing settings; approve your own request.

## Workload sponsor

- **Start here:** My work, and the requests you sponsor.
- **You do:** confirm purpose and outcome; you receive returns and decisions.
- **Never here:** approve a request you sponsor through someone else's role.

## Product or solution owner

- **Start here:** Start › *Review what I own*, *Change capacity, a limit or an envelope*, *Retire a workload*.
- **You do:** keep classification inputs, support contact and outcome evidence current; plan retirement.

## LOB delegated approver

- **Start here:** My work: routine approvals for your line of business.
- **You do:** approve within your delegation and the envelope, or decline with the reason and the evidence
  needed. Every approval has an expiry or a review date.
- **Seat reports:** the same as your line of business's seat admins, read only.
- **Never here:** decide your own request; approve above your delegated limit (it escalates to the business
  owner).

## LOB business owner (or shared-service owner)

- **Start here:** My work and the line of business summary.
- **You do:** approve envelopes and delegations, authorize overage, accept production and continuity,
  recertify and retire your workloads. You are the last escalation step for your line of business's approvals.
- **Copilot seats:** Ownership registry › Copilot seats › your line of business shows the reservation against actual seats.
  Answer the **Seats proposed for reclaim** list: Keep, or Reclaim with a reason (a delegated approver can
  answer too). Reclaim opens an ITSM task to remove the person's OIM role; the seat shows as removed after the
  next license read. Name the line of business's first seat admin in the **People for this line of business** panel. When you
  leave the role, hand the line of business over there to the person taking over; only the Platform Owner leaves a line of business with no
  owner, and FinOps no longer changes it.
- **Your seat reports:** the same as your line of business's seat admins (below): only the rows about your line of business.
- **Never here:** configure Microsoft settings; record a risk acceptance or purchase on a request where you
  recorded the budget decision.

## LOB seat admin

- **Start here:** Ownership registry › Copilot seats, then your line of business.
- **You do:** track your line of business's reserved Copilot licenses against the seats people actually hold: reserved,
  held, over the reservation (charged on top), reserved licenses not held (still charged until the April EA
  anniversary), inactive holders and the month-by-month chart. Ask for a change with **Change the
  reservation**. Name other seat admins for your line of business in the **Seat admins** panel (type a name and pick
  it), or end one.
- **Each week:** a week runs Saturday to Friday, like the weekly Copilot report. From the Monday after it, certify
  your line of business's week in the **Weekly reservation** panel of its seats page (or on Ownership registry › Weekly
  reservation, which lists your line of business's weeks). The line of business pays the larger of its peak seats in the week and its
  reservation, at the weekly rate (the monthly rate times 12, over 52). A certified week never changes; only the
  Platform Owner reopens one. Your line of business's business owner certifies it too. The months stay on Reservation summary.
- **People and their use:** the **People in the tracking group** list shows each person's Copilot interactions
  and active days over the last 4, 13 or 26 whole weeks (pick them above the list), sorts by either, and puts
  both in the CSV. **Inactive** is a seat with no Copilot use in those weeks; **Low use** is a seat with some use
  but fewer interactions than Seats.LowUseInteractions (10). Business owners see the same. If you also hold
  AI Insights' Compliance or Ad hoc reporting role, a name opens that person's Person record over the same
  weeks; the Copilot Studio people lists do the same for their period. **Licensed since** says since when each
  person has held their seat: the earlier of the day the seat read first saw it and the date of its license state
  in Microsoft 365, the date the reclaim rule goes by. A seat held from before the Workbench's first seat read shows
  that read's day (or an earlier license state date), not the day it was first assigned. It sorts, and is in the CSV.
  The Copilot Studio people lists, Duplicate review and the Detailed audit with its Exception and New hire reports
  show the same column, with the same meaning, read for the people on the page shown.
- **Your seat reports:** Exception report and Detailed audit list the people in your line of business's tracking group who
  should not be, and the people in another line of business's group who may belong in yours. New hire report lists your new
  hires and the new hires elsewhere who report up to your line of business's leader. Duplicate review lists the people in two or
  more groups where one is yours. Reservation summary shows your line of business's months and weeks. Each row from another line of business
  says why it is on your list. Hierarchy audit, Hierarchy mapping, Seat management roles and Sync and freshness are
  the Platform Owner's.
- **Never here:** see other lines of business; give any other role; name yourself; remove yourself when you are the last
  seat admin (name another one first, or ask the business owner). People get or lose a seat through the OIM
  role "<LOB> Copilot license role", not here.

The dashboard shows the same seats: Leadership › Copilot reservations, by line of business, with each figure opening the page here that shows it, and Licensing › Reservation holders, the people in each tracking group (for the Licensing role).

**The same words as AI Insights (3.9.17).** *Seat held* and *line of business* are this app's words. A seat held is Microsoft's Copilot add-on held by a person at the daily seat read; a line of business is a funding owner and its tracking group. AI Insights' license pages say *license* for what they count, and its Chargeback groups people by a directory attribute (department, division, company, country, office, employee type), not by line of business. The rate (`Seats.RatePerSeatMonth`) and the inactive days (`Seats.InactiveDays`: 28 on a new install, 60 before 3.9.17, and an upgrade keeps the value it has) are kept here, with the seat settings. AI Insights compares them with its own license price and unused-after days, and *Settings that disagree*, on Leadership › How figures are calculated and at the top of Costs and savings, says when they differ: set them to the same figure. [DASHBOARD.md](DASHBOARD.md#definitions-one-meaning-for-each-word) has every definition.

## LOB finance partner

- **Start here:** your line of business's cost centers and envelopes.
- **You do:** validate cost centers and envelopes; answer consults.
- **Seat reports:** the same as your line of business's seat admins, read only.

## Intake analyst (Governance)

- **Start here:** Approval queues › Intake.
- **You do:** check completeness, sponsorship and duplicates (B2); prepare the ITSM task from the template
  (B10).
- **Never here:** prepare fulfillment for a request you approved.

## Architect (Governance)

- **Start here:** Approval queues › Classification and Specialist reviews.
- **You do:** classify workloads (four independent fields, trigger type, meters) and review what the patterns
  do not cover.

## Platform operator (GovernanceOperator)

- **Start here:** Approval queues › Fulfillment and verification, and Governance operations.
- **You do:** configure in the admin centers through the ITSM task; verify someone else's change by read-back
  or attestation, including the deny case; run the inventory read on Sync and freshness (it needs your own
  Microsoft Entra sign-in; with Copilot seats only, Sync and freshness is the Platform Owner's); respond to consumption events; attest Microsoft 365 settings monthly on
  Attestations.
- **Never here:** verify your own configuration; verify a request you approved.

## Risk reviewer (Governance)

- **Start here:** Approval queues › Specialist reviews (Security and Risk).
- **You do:** review triggered requests and record risk acceptance, with conditions and expiry.

## FinOps lead and analyst (Governance)

- **Start here:** Approval queues › Specialist reviews (FinOps), Ownership registry › Envelopes and
  Commercial.
- **You do:** review forecasts and overages, manage envelopes and cost-center mapping, prepare commercial
  recommendations (J8), close commitments at retirement.
- **Copilot seats:** Ownership registry › Copilot seats shows the licenses bought, reserved, kept as buffer and still
  free to reserve. Record each line of business's first reservation on its page (once; every later change is a seat
  reservation request). The FinOps lead certifies each month in Governance operations › Seat chargeback:
  check the draft (reserved, assigned, over, charged seats at one rate), then **Certify this month**. A
  certified month never changes. The "No line of business" row is seats nobody is charged for: get them attributed through
  the right OIM role.
- **Seat reports:** Reservation summary, Exception report, New hire report, Detailed audit and Duplicate review for
  every line of business. A line of business's business owner is changed by that owner or the Platform Owner, not FinOps.
- **Never here:** buy or renew anything; forecasts never trigger purchases.

## Commercial approver and sourcing agent (Governance)

- **You do:** the commercial approver approves P3 and pack purchases and renewals; sourcing executes the
  approved purchase and uploads the order as evidence.

## Platform Owner and Steering

- **You do:** own the catalog, templates and the Workbench; approve RACI and template versions together
  (two different people); open intake once setup is done. You reach Admin › Workbench setup › RACI, Intake switch,
  Workbench roles, Wording and Seat groups without the Admin role.
- **With Copilot seats only:** only the Platform Owner opens Hierarchy audit, Hierarchy mapping, Seat management roles
  and Sync and freshness, and changes or clears any line of business's business owner (an owner hands over their own).
- **If nobody can give the role:** an account the site's configuration makes an administrator (`Insights:BootstrapAdmins`)
  always holds Platform Owner and can give the roles again. See [OPERATIONS.md](OPERATIONS.md), *The way back into
  Copilot Seat Management*.

## Workbench administrator (Admin)

- **You do:** configuration, integrations, notification wording and roles, on the Workbench's admin pages (under Admin, the gear at the top right).
  An Insights administrator is a Workbench administrator.
- **Never here:** approve business decisions or change decision records.

## Auditor (GovernanceAuditor)

- **You do:** read decisions, evidence and the audit trail on Governance operations › Audit trail, and export
  them. Nothing can be changed from your role.
