"""Writes the glossary as a Word document: what each word on the reports means (docs/glossary.json), how each figure
is calculated (docs/metrics.json) and where the data comes from (docs/sources.json).

The release workflow runs it after the reporting guides and attaches GLOSSARY.docx to the release, for the people
the figures are given to. The dashboard shows the same terms behind its information icons and on its Glossary page,
so the document and the reports cannot disagree.

    pip install python-docx
    python tools/dev/glossary/build_glossary.py <folder> [<release>]

It writes <folder>/GLOSSARY.md, then <folder>/GLOSSARY.docx from it.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'schema'))
from build_docx import convert  # noqa: E402


def markdown(data, release=None, metrics=None, sources=None):
    names = {t['key']: t['name'] for t in data['terms']}
    out = ['# Glossary: the words, the figures and the data', '']
    if release:
        out += [f'Written for release {release}.', '']
    out += ['Each term has one meaning, the same on every report, in the weekly email and in every download. '
            'A term marked *Proposed* is today\'s rule, waiting for the business owner\'s decision. '
            'Part 1 is the words, part 2 how each figure is calculated, part 3 where the data comes from.', '',
            '# Part 1: Terms', '']
    for s in data['sections']:
        terms = [t for t in data['terms'] if t['section'] == s['key']]
        if not terms:
            continue
        out += [f'## {s["name"]}', '', s.get('what', ''), '']
        for t in terms:
            out += [f'### {t["name"]}' + (' (Proposed)' if t.get('status') == 'proposed' else ''), '']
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
    src_names = {s['key']: s['name'] for s in (sources or [])}
    if metrics:
        out += ['# Part 2: Metrics', '', 'How each figure on the reports is calculated, who is counted, over which days, and from which data.', '']
        for s in data['sections']:
            ms = [m for m in metrics if m['section'] == s['key']]
            if not ms:
                continue
            out += [f'## {s["name"]}', '']
            for m in ms:
                out += [f'### {m["name"]}' + (' (Proposed)' if m.get('status') == 'proposed' else ''), '', f'**{m["short"]}**', '']
                for label, field in (("How it's calculated:", 'calculation'), ('Who is counted:', 'counted'), ('Days:', 'days'), ('Changed by:', 'setting')):
                    if m.get(field):
                        out += [f'*{label}* {m[field]}', '']
                for x in m.get('examples', []):
                    out += [f'*Example:* {x}', '']
                if m.get('sources'):
                    out += ['Data from ' + ', '.join(src_names.get(k, k) for k in m['sources']) + '.', '']
    if sources:
        out += ['# Part 3: Data sources', '', 'Where the figures come from: how each source is captured, from which system, how fresh it is and how far back it goes.', '']
        for d in sources:
            out += [f'## {d["name"]}', '', f'**{d["short"]}**', '']
            for label, field in (('How it is captured:', 'captured'), ('Comes from:', 'from'), ('How fresh:', 'refresh'), ('Goes back:', 'history'),
                                 ('One record is:', 'detail'), ('Kept:', 'kept'), ('What it cannot tell:', 'limits')):
                if d.get(field):
                    out += [f'*{label}* {d[field]}', '']
    return '\n'.join(out)


def read(name, part):
    path = os.path.join(HERE, '..', '..', '..', 'docs', name)
    if not os.path.exists(path):
        return []
    with open(path, encoding='utf-8') as f:
        return json.load(f).get(part, [])


if __name__ == '__main__':
    folder = sys.argv[1] if len(sys.argv) > 1 else '.'
    release = sys.argv[2] if len(sys.argv) > 2 else None
    with open(os.path.join(HERE, '..', '..', '..', 'docs', 'glossary.json'), encoding='utf-8') as f:
        data = json.load(f)
    metrics, sources = read('metrics.json', 'metrics'), read('sources.json', 'sources')
    os.makedirs(folder, exist_ok=True)
    md = os.path.join(folder, 'GLOSSARY.md')
    with open(md, 'w', encoding='utf-8', newline='\n') as f:
        f.write(markdown(data, release, metrics, sources))
    convert(md, os.path.join(folder, 'GLOSSARY.docx'), 'Glossary: the words, the figures and the data' + (f' ({release})' if release else ''))
