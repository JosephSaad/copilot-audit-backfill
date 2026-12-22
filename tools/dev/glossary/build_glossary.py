"""Writes the glossary as a Word document, from docs/glossary.json: what each word on the reports means.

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


def markdown(data, release=None):
    names = {t['key']: t['name'] for t in data['terms']}
    out = ['# Glossary: what the words on the reports mean', '']
    if release:
        out += [f'Written for release {release}.', '']
    out += ['Each term has one meaning, the same on every report, in the weekly email and in every download. '
            'A term marked *Proposed* is today\'s rule, waiting for the business owner\'s decision.', '']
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
    return '\n'.join(out)


if __name__ == '__main__':
    folder = sys.argv[1] if len(sys.argv) > 1 else '.'
    release = sys.argv[2] if len(sys.argv) > 2 else None
    with open(os.path.join(HERE, '..', '..', '..', 'docs', 'glossary.json'), encoding='utf-8') as f:
        data = json.load(f)
    os.makedirs(folder, exist_ok=True)
    md = os.path.join(folder, 'GLOSSARY.md')
    with open(md, 'w', encoding='utf-8', newline='\n') as f:
        f.write(markdown(data, release))
    convert(md, os.path.join(folder, 'GLOSSARY.docx'), 'Glossary: what the words on the reports mean' + (f' ({release})' if release else ''))
