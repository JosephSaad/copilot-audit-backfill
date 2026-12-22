"""Tests for the glossary tools: applying the changes the CoE approved, and writing the Word Reporting Directory's text.

    python -m unittest tools/dev/glossary/test_glossary_tools.py
"""
import json
import os
import shutil
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import apply_changes  # noqa: E402

REPO = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..'))


class ApplyChanges(unittest.TestCase):
    def setUp(self):
        self.docs = tempfile.mkdtemp()
        shutil.copy(os.path.join(REPO, 'docs', 'glossary.json'), self.docs)
        with open(os.path.join(self.docs, 'glossary.json'), encoding='utf-8') as f:
            self.session = next(t for t in json.load(f)['terms'] if t['key'] == 'session')

    def tearDown(self):
        shutil.rmtree(self.docs)

    def read(self):
        with open(os.path.join(self.docs, 'glossary.json'), encoding='utf-8') as f:
            return {t['key']: t for t in json.load(f)['terms']}

    def test_applies_an_approved_change_whose_text_is_as_exported(self):
        r = apply_changes.apply([{'id': 1, 'subject': 'Term', 'key': 'session', 'field': 'Short',
                                  'now': self.session['short'], 'approved': 'A new meaning.', 'why': 'Readers found it vague.',
                                  'approvedBy': 'kim@contoso.com', 'approvedUtc': '2027-01-05T10:00:00Z', 'feedbackIds': [4, 9]}], self.docs, release='4.0.1')
        self.assertEqual(r[0][1], 'applied')
        after = self.read()['session']
        self.assertEqual(after['short'], 'A new meaning.')
        # The change is the entry's history: what it said before, why, which approved change, in which release; never a sign-in.
        self.assertEqual(after['changes'], [{'release': '4.0.1', 'field': 'short', 'was': self.session['short'], 'why': 'Readers found it vague.',
                                             'approvedBy': 'a Glossary manager (change 1)', 'approvedUtc': '2027-01-05T10:00:00Z', 'feedbackIds': [4, 9]}])
        # Its number never changes.
        self.assertEqual(after['ref'], self.session['ref'])
        with open(os.path.join(self.docs, 'glossary.json'), 'rb') as f:
            raw = f.read()
        self.assertIn(b'\r\n', raw)
        self.assertFalse(raw.startswith(b'\xef\xbb\xbf'))

    def test_holds_back_a_change_whose_text_moved_since_the_export(self):
        r = apply_changes.apply([{'id': 2, 'subject': 'term', 'key': 'session', 'field': 'short',
                                  'now': 'What it said a month ago.', 'approved': 'x'}], self.docs, release='4.0.1')
        self.assertEqual(r[0][1], 'conflict')
        self.assertEqual(self.read()['session']['short'], self.session['short'])
        self.assertNotIn('changes', self.read()['session'])

    def test_unknown_keys_and_fields_are_reported_not_applied(self):
        r = apply_changes.apply([{'id': 3, 'subject': 'term', 'key': 'no-such-term', 'field': 'short', 'now': '', 'approved': 'x'},
                                 {'id': 4, 'subject': 'term', 'key': 'session', 'field': 'name', 'now': '', 'approved': 'x'},
                                 {'id': 5, 'subject': 'term', 'key': 'session', 'field': 'status', 'now': '', 'approved': 'maybe'}], self.docs, release='4.0.1')
        self.assertEqual([x[1] for x in r], ['unknown', 'unknown', 'unknown'])

    def test_examples_from_lines_and_a_dry_run_writes_nothing(self):
        before = open(os.path.join(self.docs, 'glossary.json'), 'rb').read()
        r = apply_changes.apply([{'id': 6, 'subject': 'term', 'key': 'session', 'field': 'examples',
                                  'now': self.session['examples'], 'approved': 'One\n\nTwo'}], self.docs, dry=True)
        self.assertEqual(r[0][1], 'applied')
        self.assertEqual(open(os.path.join(self.docs, 'glossary.json'), 'rb').read(), before)
        apply_changes.apply([{'id': 6, 'subject': 'term', 'key': 'session', 'field': 'examples',
                              'now': self.session['examples'], 'approved': 'One\n\nTwo'}], self.docs, release='4.0.1')
        self.assertEqual(self.read()['session']['examples'], ['One', 'Two'])
        self.assertEqual(self.read()['session']['changes'][0]['was'], self.session['examples'])

    def test_a_release_is_needed_unless_a_dry_run(self):
        change = [{'id': 8, 'subject': 'term', 'key': 'session', 'field': 'short', 'now': self.session['short'], 'approved': 'New.'}]
        with self.assertRaises(ValueError):
            apply_changes.apply(change, self.docs)
        self.assertEqual(apply_changes.apply(change, self.docs, dry=True)[0][1], 'applied')
        self.assertEqual(self.read()['session']['short'], self.session['short'])

    def test_a_second_change_adds_a_second_row(self):
        apply_changes.apply([{'id': 9, 'subject': 'term', 'key': 'session', 'field': 'short', 'now': self.session['short'], 'approved': 'One.'}], self.docs, release='4.0.1')
        apply_changes.apply([{'id': 10, 'subject': 'term', 'key': 'session', 'field': 'short', 'now': 'One.', 'approved': 'Two.'}], self.docs, release='4.0.2')
        rows = self.read()['session']['changes']
        self.assertEqual([(r['release'], r['was']) for r in rows], [('4.0.1', self.session['short']), ('4.0.2', 'One.')])

    def test_reads_the_json_block_of_the_export(self):
        text = '# Approved glossary changes\n\nApply these.\n\n```json\n{"changes": [{"id": 7}]}\n```\n'
        self.assertEqual(apply_changes.changes_of(text), [{'id': 7}])
        with self.assertRaises(SystemExit):
            apply_changes.changes_of('no block')


class ReferenceNumbers(unittest.TestCase):
    """The permanent numbers, as the files hold them (GlossaryTests checks the same in the dashboard)."""

    def test_every_entry_has_its_own_number_never_reused(self):
        import re
        for name, part, prefix, digits in (('glossary.json', 'terms', 'T', 3), ('metrics.json', 'metrics', 'M', 3), ('sources.json', 'sources', 'D', 2)):
            with open(os.path.join(REPO, 'docs', name), encoding='utf-8') as f:
                data = json.load(f)
            refs = [e['ref'] for e in data[part]]
            self.assertTrue(all(re.fullmatch(prefix + r'-\d{%d,}' % digits, r) for r in refs), name)
            self.assertEqual(len(refs), len(set(refs)), name)
            self.assertIn('retired', data, name)
            self.assertFalse({r['ref'] for r in data['retired']} & set(refs), name)


class WordReportingDirectory(unittest.TestCase):
    def test_has_the_four_sections_what_changed_and_every_entry_with_its_number(self):
        import importlib.util
        spec = importlib.util.spec_from_file_location('bg', os.path.join(REPO, 'tools', 'dev', 'glossary', 'build_glossary.py'))
        try:
            bg = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(bg)
        except ImportError:
            self.skipTest('python-docx is not installed')
        with open(os.path.join(REPO, 'docs', 'glossary.json'), encoding='utf-8') as f:
            data = json.load(f)
        metrics, sources = bg.read('metrics.json', 'metrics'), bg.read('sources.json', 'sources')
        md = bg.markdown(data, '9.9.9', metrics, sources, bg.read_process())
        for heading in ('# Reporting Directory', '# 1 Definitions and terms', '# 2 Metrics and targets', '## Metrics with a target',
                        '# 3 Data sources', '# 4 Processes', '# What changed'):
            self.assertIn('\n' + heading + '\n', '\n' + md)
        for t in data['terms']:
            self.assertIn(f'### {t["ref"]} {t["name"]}', md)
        for m in metrics:
            self.assertIn(f'### {m["ref"]} {m["name"]}', md)
        for d in sources:
            self.assertIn(f'## {d["ref"]} {d["name"]}', md)
        self.assertIn('first published version', md)
        # A change shows under its entry and in What changed, newest release first.
        data['terms'][0]['changes'] = [{'release': '4.0.1', 'field': 'short', 'was': 'Old words.', 'why': 'Clearer.', 'approvedBy': 'kim@contoso.com', 'approvedUtc': '2027-01-05T10:00:00Z'}]
        md = bg.markdown(data, '9.9.9', metrics, sources, bg.read_process(), [{'ref': 'M-999', 'name': 'Gone', 'release': '4.0.2', 'why': 'Removed.'}])
        self.assertIn('*Changed in 4.0.1:* the meaning was "Old words." Why: Clearer. Approved by kim@contoso.com on 2027-01-05.', md)
        self.assertLess(md.index('## Release 4.0.2'), md.index('## Release 4.0.1'))
        self.assertIn('| M-999 | Gone | Retired |', md)


if __name__ == '__main__':
    unittest.main()
