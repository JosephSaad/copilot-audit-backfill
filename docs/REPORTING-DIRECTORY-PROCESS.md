# Reporting Directory: how definitions are kept

How the reports' definitions, metrics and data sources are asked about, reviewed, changed and shown as changed: who
does each step, on which page, with which button. It is written for the data and analytics team, so that someone who
picks this up in six months can follow it without help. The Glossary page shows it on its Processes tab, and it is
section 4 of the Word Reporting Directory (REPORTING-DIRECTORY.docx) attached to every release.

## Who does what

- **Any reader**: anyone signed in to the dashboard. Reads definitions, rates them, asks questions and suggests changes.
- **Glossary manager**: a member of the Center of Excellence (CoE) given the Glossary manager role in Admin › Access.
  Full administrators have it without the role. Answers readers, proposes and approves changes, and hands the approved
  changes over for a release.
- **The release**: prepared with Claude Code in the product's repository. Applies the approved changes to the
  directory's files, adds the history row to each entry it changes, and checks that every report, the weekly email,
  Power BI and the guides agree with the new wording.
- **An administrator who installs releases**: installs the release on the dashboard's web servers, as for any other
  release.

## The one rule: nobody edits a definition in the dashboard

A definition is part of the product, like the report that uses it. If it could be edited on a page, the reports could
say one thing and the definition another. So every change is approved on the Glossary review, then made in a release,
which checks the reports against it. There is no edit button anywhere, and none should be added.

## Every entry has a permanent number

- Terms are numbered **T-001**, **T-002** and on; metrics **M-001** and on; data sources **D-01** and on.
- A number is given once and never changed. It is never given to another entry, even after its entry is retired.
- A new entry gets the next number above the highest ever used for its kind, retired numbers included. With terms up
  to T-219 and T-220 retired, the next new term is T-221.
- The number is shown beside the name everywhere: on the Glossary page, in Terms on this page, in the CSV downloads, in
  the Word Reporting Directory and in the Power BI model's descriptions.
- Typing a number finds its entry: `M-210`, `M210`, `m 210` or `metric 210` in the Glossary page's search (on any of its
  tabs) or in a report's Terms on this page.

## How a reader asks a question or suggests a change

1. **Any reader** opens the entry: select an information icon (i) on a report, or Terms on this page, or find it on
   the Glossary page.
2. Under the entry, they answer **Was this clear?** with **Useful**, **Not useful** or **Vague**. One vote a person an
   entry; voting again changes it.
3. To say more, they select **Ask a question or suggest a change**, choose what it is (**A question**, **A better
   definition**, **More explanation** or **An example**), write it in their own words and select **Send**.
4. The reader sees where it stands, and the answer, on the Glossary page under **Your questions and suggestions**.

## How the CoE reviews

1. A **Glossary manager** opens the Glossary page and selects **Open the Glossary review** (the page is
   `/glossary-review`). It shows how many questions, proposals and approved changes wait.
2. On the **Questions and suggestions** tab, for each item they either:
   - **Answer** it, then **Save the reply**: the reader reads the reply. Use this when the definition is right and only needed explaining.
   - **Reject** it, with the reason the reader reads.
   - **Propose a change**: choose the part of the entry (its meaning, longer text, examples, status, or a metric's or
     data source's own fields), write the new wording and why. Nobody approves their own proposal: it waits for
     another Glossary manager.
3. On the **Proposed changes** tab, another Glossary manager **Approve**s or **Reject**s each proposal. An approved
   change can still be rejected until a release carries it.
4. The **Entries by rating** tab lists the entries readers find least clear: a good place to look for wording to improve.

## How approved changes are compiled and handed over

1. A **Glossary manager** opens the **Approved changes** tab. It lists every approved change no release has carried
   yet: the entry and its number, the text now, the approved text, why, the readers' items it answers and who approved it.
2. They select **Download for Claude**. It downloads `glossary-changes-<date>.md`: the instructions for the release
   and the changes themselves. **Download as CSV** and **Print** give the same list for a meeting or a record.
3. They hand the file to whoever prepares the next release.

## How a change lands in a release

1. **The release** runs `python tools/dev/glossary/apply_changes.py glossary-changes-<date>.md --release <release>`.
   It changes the entry's text in the directory's files and adds a row to the entry's history: the release, what it
   said before, why, who approved it and when. A change whose text moved since the download is not applied and is
   reported as a conflict.
2. **The release** checks every report, the weekly email, Power BI and the guides that use the entry against the new
   wording, and changes the code where a metric's calculation must match. Any change it cannot make is reported with
   the reason.
3. **An administrator** installs the release.
4. A **Glossary manager** opens **Approved changes**, fills in **Mark done in a release** with the changes the release
   carried and the release number, and selects **Mark done**. The readers who asked see **Changed in release X** under
   Your questions and suggestions.

## How to show that a definition changed

- Under every entry on the Glossary page, and in Terms on this page, the entry says when it was first published and
  lists each change: the release, what it said before, why and who approved it.
- The Glossary page's **What changed** tab lists every change by release, newest first, with entries added and retired.
- The Word Reporting Directory ends with the same What changed list.
- Until the first change, every entry says it was first published in 4.0.0, the first published version.

## How to answer "what does metric M-210 mean?"

1. Type `M-210` in the Glossary page's search (or in Terms on this page on any report).
2. The entry shows what the figure shows, **How it's calculated**, **Who is counted**, the **Days** it covers, any
   setting that changes it, its target if it has one, and its terms.
3. **Data from** names its data sources: select one to see how that data is captured, from which system, how fresh it
   is, how far back it goes and what it cannot tell.
4. A report that shows the figure has a **How it's calculated** button under it, which opens the same entry.

## How to add a new term or metric

1. Anyone suggests it, or a **Glossary manager** writes it up, as a question or suggestion on the nearest entry, or on
   the Glossary review's **Propose a change** with the wording in **Why**.
2. It is approved like any change, then handed over with Download for Claude.
3. **The release** adds the entry to the directory's files with the next number for its kind, the release as its
   first published version, and the reports that should carry it.

## How to retire an entry

1. A **Glossary manager** proposes it like a change, saying why (the figure was removed, or two terms became one).
2. **The release** takes the entry out of its file and adds it to that file's retired list with its number, name,
   the release and why. Its number is never given again; searching for it says it was retired, when and why.
3. The pages that used it are changed in the same release, so no report names a retired entry.

## Who owns each entry

Every term, metric and data source has an **owner**: the team or role that answers for its wording and keeps it
current. Readers' questions about an entry go to its owner.

1. A **Glossary manager** opens the Glossary page's **Owners** tab and, under **Set an owner**, chooses what the owner
   applies to: the whole directory, one section (its terms and metrics), or one entry by its number.
2. They give the owner as a team or a role, not a person, so the directory still holds when people change jobs, and
   optionally a contact such as a shared mailbox. **Save the owner**. Saving again for the same entry, section or the
   whole directory changes it; the × beside an owner removes it.
3. An entry's own owner comes first, then its section's, then the whole directory's. Each entry shows its owner and
   where it was set. **Every entry and its owner** lists the entries waiting for an owner first, and downloads as CSV.

Owners are kept in the dashboard's database, not in the product's files, so setting one needs no release and changes
no definition. Each change is recorded in the audit log. The Word Reporting Directory is built from the product's
files, so it does not list owners: download them from the Owners tab.

## Targets

Some metrics are held to a target the dashboard already has: an adoption goal administrators set by a date (Admin ›
Targets and assumptions, Adoption and value tab), or a level a figure is judged against, such as the share of licenses
kept spare. The metric's entry shows the target and where it is set, and the Metrics tab lists them under **Metrics
with a target**. Administrators change a target's value on its Admin page; its meaning changes like any definition.
There is no OKR editor: full objectives and key results wait until the CoE defines its objectives.

## Where the files live

- `docs/glossary.json` (terms), `docs/metrics.json` (metrics), `docs/sources.json` (data sources): the directory itself,
  with each entry's number and history and each file's retired list. The dashboard is built with them.
- `docs/REPORTING-DIRECTORY-PROCESS.md`: this guide.
- `tools/dev/glossary/apply_changes.py`: applies a Download for Claude file in a release.
- `tools/dev/glossary/build_glossary.py`: writes the Word Reporting Directory, `REPORTING-DIRECTORY.docx`, attached to
  every release.
- `powerbi/generate_model.py`: writes the Power BI model, whose measures carry their term's number and meaning.
