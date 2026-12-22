"""Applies the glossary changes the CoE approved to the glossary's files, for the next release.

The dashboard's Glossary review exports the approved changes ("Download for Claude"): a Markdown file whose fenced
json block lists each change (subject, key, field, the text now, the approved text). Nobody changes a definition in
the dashboard: the change is made here, in docs/glossary.json, docs/metrics.json and docs/sources.json, and the
release then checks that every report, the weekly email, Power BI and the guides agree with it.

    python tools/dev/glossary/apply_changes.py <glossary-changes-yyyy-mm-dd.md> [--dry-run]

A change whose "now" no longer matches the file (the text changed since it was exported) is not applied, and is
listed as a conflict. It prints one line for each change id: applied, unchanged, conflict or unknown.
"""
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


def apply(changes, docs=DOCS, dry=False):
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
        entry[field] = new
        results.append((cid, 'applied', f'{subject} {entry["key"]} {field}'))
    if not dry:
        for name, data in loaded.items():
            with open(os.path.join(docs, name), 'w', encoding='utf-8', newline='\r\n') as f:
                f.write(json.dumps(data, indent=2, ensure_ascii=False) + '\n')
    return results


if __name__ == '__main__':
    if len(sys.argv) < 2:
        raise SystemExit(__doc__)
    with open(sys.argv[1], encoding='utf-8') as f:
        results = apply(changes_of(f.read()), dry='--dry-run' in sys.argv)
    for cid, what, detail in results:
        print(f'{cid}\t{what}\t{detail}')
    print(f'{sum(1 for r in results if r[1] == "applied")} applied, {sum(1 for r in results if r[1] == "conflict")} conflicts, '
          f'{sum(1 for r in results if r[1] == "unknown")} unknown, {sum(1 for r in results if r[1] == "unchanged")} unchanged')
