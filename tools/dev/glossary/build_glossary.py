"""Writes the Reporting Directory as a Word document: the CoE's reference for the reports, in four sections and a list
of what changed.

1. Definitions and terms: what each word on the reports means (docs/glossary.json).
2. Metrics and targets: how each figure is calculated, and the targets the dashboard already holds some to
   (docs/metrics.json).
3. Data sources: where the data comes from (docs/sources.json).
4. Processes: how a definition is asked about, reviewed, approved, changed in a release and shown as changed
   (docs/REPORTING-DIRECTORY-PROCESS.md, the same text as the Glossary page's Processes tab).
Then What changed: every change a release made to an entry, newest release first.

Every entry carries its permanent number (T-012, M-210, D-03). The release workflow runs it after the reporting
guides and attaches REPORTING-DIRECTORY.docx to the release. The dashboard shows the same entries behind its
information icons and on its Glossary page, so the document and the reports cannot disagree.

    pip install python-docx
    python tools/dev/glossary/build_glossary.py <folder> [<release>]

It writes <folder>/REPORTING-DIRECTORY.md, then <folder>/REPORTING-DIRECTORY.docx from it.
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DOCS = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'docs'))
TITLE = 'Reporting Directory'
FIRST_RELEASE = '4.0.0'
PROCESS = 'REPORTING-DIRECTORY-PROCESS.md'

# What a change's field is, in words (Glossary.FieldMeaning in the dashboard says the same).
FIELDS = {
    'short': 'the meaning', 'more': 'the longer explanation', 'examples': 'the examples', 'status': 'the status',
    'name': 'the name', 'words': 'the words on reports', 'calculation': "how it's calculated", 'counted': 'who is counted',
    'days': 'the days', 'setting': 'what changes it', 'captured': 'how it is captured', 'from': 'where it comes from',
    'refresh': 'how fresh it is', 'history': 'how far back it goes', 'detail': 'what one record is',
    'kept': 'how long it is kept', 'limits': 'what it cannot tell',
}


def version(release):
    try:
        return tuple(int(x) for x in str(release).split('.'))
    except ValueError:
        return (0,)


def was_text(was):
    return ' / '.join(was) if isinstance(was, list) else str(was or '')


def quoted(text):
    """What a field said, in quotes, ending in a stop inside them."""
    text = text.strip()
    return f'"{text}"' if text.endswith(('.', '!', '?')) else f'"{text}."'


def change_line(c):
    line = f'*Changed in {c.get("release", "")}:* {FIELDS.get(str(c.get("field", "")).lower(), c.get("field", ""))} was {quoted(was_text(c.get("was")))}'
    if c.get('why'):
        line += f' Why: {c["why"].rstrip(".")}.'
    if c.get('approvedBy') and c['approvedBy'] != 'hidden':
        line += f' Approved by {c["approvedBy"]}' + (f' on {c["approvedUtc"][:10]}' if c.get('approvedUtc') else '') + '.'
    return line


def history(entry):
    """An entry's history lines: only where it has one (entries first published in the first release say nothing)."""
    out = []
    since = entry.get('since') or FIRST_RELEASE
    if since != FIRST_RELEASE:
        out += [f'*First published in {since}.*', '']
    for c in sorted(entry.get('changes', []), key=lambda c: version(c.get('release')), reverse=True):
        out += [change_line(c), '']
    return out


def target_line(t):
    value = f'{t["default"]:g}{t.get("unit", "")} unless changed, ' if t.get('setting') and t.get('default') is not None else ''
    return f'*Target:* {value}{t.get("where", "")}. {t.get("text", "")}'


def process_lines(text):
    """The process guide without its own title, its headings one level down, to sit under section 4."""
    out, fenced = [], False
    for line in text.replace('\r\n', '\n').split('\n'):
        if line.lstrip().startswith('```'):
            fenced = not fenced
        if not fenced and line.startswith('# '):
            continue
        if not fenced and re.match(r'^#{2,5} ', line):
            line = '#' + line
        out.append(line)
    return out


def markdown(data, release=None, metrics=None, sources=None, process=None, retired=None):
    """The document as Markdown. retired: the entries taken out of the three files (ref, name, release, why)."""
    names = {t['key']: t['name'] for t in data['terms']}
    out = [f'# {TITLE}', '']
    if release:
        out += [f'Written for release {release}.', '']
    out += ['The Center of Excellence\'s reference for the reports: what each word means, how each figure is calculated and '
            'the targets some are held to, where the data comes from, and how definitions are kept and changed. '
            'Each entry has one meaning, the same on every report, in the weekly email, in Power BI and in every download.', '',
            'Every entry has a permanent number: **T** for a term (T-012), **M** for a metric (M-210), **D** for a data source (D-03). '
            'A number is never changed and never given to another entry, even after its entry is retired, so "metric 210" means the same thing next year. '
            'Type a number in the Glossary page\'s search, or in a report\'s Terms on this page, to open the entry.', '',
            f'Every entry was first published in {FIRST_RELEASE} unless it says otherwise; any change since is listed under it and in What changed at the end. '
            'An entry marked *Proposed* is today\'s rule, waiting for the business owner\'s decision.', '',
            '# 1 Definitions and terms', '']
    for s in data['sections']:
        terms = [t for t in data['terms'] if t['section'] == s['key']]
        if not terms:
            continue
        out += [f'## {s["name"]}', '', s.get('what', ''), '']
        for t in terms:
            out += [f'### {t.get("ref", "")} {t["name"]}'.replace('###  ', '### ') + (' (Proposed)' if t.get('status') == 'proposed' else ''), '']
            out += [f'**{t["short"]}**', '']
            if t.get('more'):
                out += [t['more'], '']
            for x in t.get('examples', []):
                out += [f'*Example:* {x}', '']
            nots = [names[k] for k in t.get('notSameAs', []) if k in names]
            if nots:
                out += ['Not the same as ' + ', '.join(nots) + '.', '']
            if t.get('alsoCalled'):
                out += ['Reports do not call it ' + ' or '.join(f'"{a}"' for a in t['alsoCalled']) + '.', '']
            out += history(t)
    src_names = {s['key']: s['name'] for s in (sources or [])}
    if metrics:
        out += ['# 2 Metrics and targets', '', 'How each figure on the reports is calculated, who is counted, over which days, and from which data.', '']
        targeted = [m for m in metrics if m.get('target')]
        if targeted:
            out += ['## Metrics with a target', '',
                    'The figures the dashboard already holds to a target: an adoption goal administrators set by a date, or a level a figure is judged '
                    'against. A setting shows its default here; the Glossary page shows each target as administrators set it today. There is no OKR editor: '
                    'full objectives and key results wait until the CoE defines its objectives.', '']
            for m in targeted:
                out += [f'- **{m.get("ref", "")} {m["name"]}**: ' + target_line(m['target']).replace('*Target:* ', '')]
            out += ['']
        for s in data['sections']:
            ms = [m for m in metrics if m['section'] == s['key']]
            if not ms:
                continue
            out += [f'## {s["name"]}', '']
            for m in ms:
                out += [f'### {m.get("ref", "")} {m["name"]}'.replace('###  ', '### ') + (' (Proposed)' if m.get('status') == 'proposed' else ''), '', f'**{m["short"]}**', '']
                for label, field in (("How it's calculated:", 'calculation'), ('Who is counted:', 'counted'), ('Days:', 'days'), ('Changed by:', 'setting')):
                    if m.get(field):
                        out += [f'*{label}* {m[field]}', '']
                if m.get('target'):
                    out += [target_line(m['target']), '']
                for x in m.get('examples', []):
                    out += [f'*Example:* {x}', '']
                if m.get('sources'):
                    out += ['Data from ' + ', '.join(src_names.get(k, k) for k in m['sources']) + '.', '']
                out += history(m)
    if sources:
        out += ['# 3 Data sources', '', 'Where the figures come from: how each source is captured, from which system, how fresh it is and how far back it goes.', '']
        for d in sources:
            out += [f'## {d.get("ref", "")} {d["name"]}'.replace('##  ', '## '), '', f'**{d["short"]}**', '']
            for label, field in (('How it is captured:', 'captured'), ('Comes from:', 'from'), ('How fresh:', 'refresh'), ('Goes back:', 'history'),
                                 ('One record is:', 'detail'), ('Kept:', 'kept'), ('What it cannot tell:', 'limits')):
                if d.get(field):
                    out += [f'*{label}* {d[field]}', '']
            out += history(d)
    if process:
        out += ['# 4 Processes', ''] + process_lines(process) + ['']
    out += ['# What changed', '']
    rows = []
    for kind, items in (('term', data['terms']), ('metric', metrics or []), ('source', sources or [])):
        for e in items:
            if (e.get('since') or FIRST_RELEASE) != FIRST_RELEASE:
                rows.append((e['since'], e.get('ref', ''), e['name'], 'Added', '', ''))
            for c in e.get('changes', []):
                rows.append((c.get('release', ''), e.get('ref', ''), e['name'], FIELDS.get(str(c.get('field', '')).lower(), c.get('field', '')),
                             was_text(c.get('was')), c.get('why', '')))
    for r in (data.get('retired') or []) + list(retired or []):
        rows.append((r.get('release', ''), r.get('ref', ''), r.get('name', ''), 'Retired', '', r.get('why', '')))
    if not rows:
        out += [f'Nothing has changed yet: {FIRST_RELEASE} is the first published version. Every term, metric and data source is as it was first published.', '']
    for rel in sorted({r[0] for r in rows}, key=version, reverse=True):
        out += [f'## Release {rel}', '', '| Number | Entry | What changed | Before | Why |', '|---|---|---|---|---|']
        for r in sorted((r for r in rows if r[0] == rel), key=lambda r: r[1]):
            out += ['| ' + ' | '.join(str(x).replace('|', '/').replace('\n', ' ') for x in r[1:]) + ' |']
        out += ['']
    return '\n'.join(out)


def read(name, part):
    path = os.path.join(DOCS, name)
    if not os.path.exists(path):
        return []
    with open(path, encoding='utf-8') as f:
        return json.load(f).get(part, [])


def read_process():
    path = os.path.join(DOCS, PROCESS)
    if not os.path.exists(path):
        return None
    with open(path, encoding='utf-8') as f:
        return f.read()


if __name__ == '__main__':
    sys.path.insert(0, os.path.join(HERE, '..', 'schema'))
    from build_docx import convert  # noqa: E402
    folder = sys.argv[1] if len(sys.argv) > 1 else '.'
    release = sys.argv[2] if len(sys.argv) > 2 else None
    with open(os.path.join(DOCS, 'glossary.json'), encoding='utf-8') as f:
        data = json.load(f)
    metrics, sources = read('metrics.json', 'metrics'), read('sources.json', 'sources')
    os.makedirs(folder, exist_ok=True)
    md = os.path.join(folder, 'REPORTING-DIRECTORY.md')
    with open(md, 'w', encoding='utf-8', newline='\n') as f:
        f.write(markdown(data, release, metrics, sources, read_process(), read('metrics.json', 'retired') + read('sources.json', 'retired')))
    convert(md, os.path.join(folder, 'REPORTING-DIRECTORY.docx'), TITLE + (f' ({release})' if release else ''))
