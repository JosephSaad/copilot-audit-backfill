"""Applies the glossary changes the CoE approved to the glossary's files, for the next release.

The dashboard's Glossary review exports the approved changes ("Download for Claude"): a Markdown file whose fenced
json block lists each change (subject, key, field, the text now, the approved text). Nobody changes a definition in
the dashboard: the change is made here, in docs/glossary.json, docs/metrics.json and docs/sources.json, and the
release then checks that every report, the weekly email, Power BI and the guides agree with it.

    python tools/dev/glossary/apply_changes.py <glossary-changes-yyyy-mm-dd.md> --release X.Y.Z
    python tools/dev/glossary/apply_changes.py <glossary-changes-yyyy-mm-dd.md> --dry-run

A change whose "now" no longer matches the file (the text changed since it was exported) is not applied, and is
listed as a conflict. It prints one line for each change id: applied, unchanged, conflict or unknown.

Each change applied adds a row to its entry's "changes" (its history): the release, the field, what it said before
("was"), why, who approved it and when, and the readers' questions and suggestions it answers. The Glossary page,
its What changed tab and the Word Reporting Directory show them. --release names the release that carries the
changes, and is needed unless --dry-run. Nothing else in an entry is touched: its "ref" (T-012, M-210, D-03) never
changes.
"""
import argparse
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
DOCS = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'docs'))
FILES = {'term': ('glossary.json', 'terms'), 'metric': ('metrics.json', 'metrics'), 'source': ('sources.json', 'sources')}
FIELDS = {
    'term': {'short', 'more', 'examples', 'status'},
    'metric': {'short', 'calculation', 'counted', 'days', 'examples', 'status'},
    'source': {'short', 'captured', 'from', 'refresh', 'history', 'detail', 'kept', 'limits'},
}


def changes_of(text):
    m = re.search(r'```json\s*\n(.*?)\n```', text, re.S)
    if not m:
        raise SystemExit('No ```json block in the file: is it the "Download for Claude" export?')
    return json.loads(m.group(1)).get('changes', [])


def same(a, b):
    norm = lambda v: [' '.join(x.split()) for x in v] if isinstance(v, list) else ' '.join(str(v or '').split())
    return norm(a) == norm(b)


def history_row(c, field, was, release):
    """The row an applied change adds to its entry's history. Who approved it is named by the change's number in the
    dashboard's Glossary review, where the approval and its sign-in are kept and audited: the product's files carry no
    person's sign-in."""
    by = f"a Glossary manager (change {c['id']})" if c.get('id') is not None else 'a Glossary manager'
    return {'release': release, 'field': field, 'was': was, 'why': c.get('why') or '', 'approvedBy': by,
            'approvedUtc': c.get('approvedUtc'), 'feedbackIds': list(c.get('feedbackIds') or [])}


def apply(changes, docs=DOCS, dry=False, release=None):
    if not dry and not release:
        raise ValueError('name the release that carries the changes (--release X.Y.Z)')
    loaded, results = {}, []
    for c in changes:
        cid, subject, field = c.get('id'), str(c.get('subject', '')).lower(), str(c.get('field', '')).lower()
        if subject not in FILES or field not in FIELDS[subject]:
            results.append((cid, 'unknown', f'{subject} has no field {field} a change may set'))
            continue
        name, part = FILES[subject]
        if name not in loaded:
            path = os.path.join(docs, name)
            if not os.path.exists(path):
                results.append((cid, 'unknown', f'{name} does not exist'))
                continue
            with open(path, encoding='utf-8') as f:
                loaded[name] = json.load(f)
        entry = next((e for e in loaded[name].get(part, []) if e.get('key') == c.get('key')), None)
        if entry is None:
            results.append((cid, 'unknown', f'no {subject} {c.get("key")}'))
            continue
        now, new = entry.get(field, [] if field == 'examples' else ''), c.get('approved')
        if field == 'status':
            new = str(new).lower()
            if new not in ('agreed', 'proposed'):
                results.append((cid, 'unknown', f'status {new}'))
                continue
        if field == 'examples' and isinstance(new, str):
            new = [x.strip() for x in new.splitlines() if x.strip()]
        if same(now, new):
            results.append((cid, 'unchanged', f'{subject} {entry["key"]} {field} already says it'))
            continue
        if not same(now, c.get('now', now)):
            results.append((cid, 'conflict', f'{subject} {entry["key"]} {field} changed since the export'))
            continue
        entry.setdefault('changes', []).append(history_row(c, field, now, release or 'dry run'))
        entry[field] = new
        results.append((cid, 'applied', f'{subject} {entry.get("ref", "")} {entry["key"]} {field}'.replace('  ', ' ')))
    if not dry:
        for name, data in loaded.items():
            with open(os.path.join(docs, name), 'w', encoding='utf-8', newline='\r\n') as f:
                f.write(json.dumps(data, indent=2, ensure_ascii=False) + '\n')
    return results


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description='Applies the approved glossary changes ("Download for Claude") for a release.')
    parser.add_argument('file', help='the glossary-changes-yyyy-mm-dd.md file the Glossary review downloaded')
    parser.add_argument('--release', help='the release that carries the changes, such as 4.0.1 (needed unless --dry-run)')
    parser.add_argument('--dry-run', action='store_true', help='say what would be applied, and write nothing')
    args = parser.parse_args()
    if not args.dry_run and not args.release:
        parser.error('--release is needed unless --dry-run')
    if args.release and not re.fullmatch(r'\d+\.\d+\.\d+', args.release):
        parser.error('--release is a release number such as 4.0.1')
    with open(args.file, encoding='utf-8') as f:
        results = apply(changes_of(f.read()), dry=args.dry_run, release=args.release)
    for cid, what, detail in results:
        print(f'{cid}\t{what}\t{detail}')
    print(f'{sum(1 for r in results if r[1] == "applied")} applied, {sum(1 for r in results if r[1] == "conflict")} conflicts, '
          f'{sum(1 for r in results if r[1] == "unknown")} unknown, {sum(1 for r in results if r[1] == "unchanged")} unchanged')
