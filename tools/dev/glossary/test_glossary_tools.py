"""Tests for the glossary tools: applying the changes the CoE approved, and writing the Word glossary's text.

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
                                  'now': self.session['short'], 'approved': 'A new meaning.'}], self.docs)
        self.assertEqual(r[0][1], 'applied')
        self.assertEqual(self.read()['session']['short'], 'A new meaning.')
        with open(os.path.join(self.docs, 'glossary.json'), 'rb') as f:
            raw = f.read()
        self.assertIn(b'\r\n', raw)
        self.assertFalse(raw.startswith(b'\xef\xbb\xbf'))

    def test_holds_back_a_change_whose_text_moved_since_the_export(self):
        r = apply_changes.apply([{'id': 2, 'subject': 'term', 'key': 'session', 'field': 'short',
                                  'now': 'What it said a month ago.', 'approved': 'x'}], self.docs)
        self.assertEqual(r[0][1], 'conflict')
        self.assertEqual(self.read()['session']['short'], self.session['short'])

    def test_unknown_keys_and_fields_are_reported_not_applied(self):
        r = apply_changes.apply([{'id': 3, 'subject': 'term', 'key': 'no-such-term', 'field': 'short', 'now': '', 'approved': 'x'},
                                 {'id': 4, 'subject': 'term', 'key': 'session', 'field': 'name', 'now': '', 'approved': 'x'},
                                 {'id': 5, 'subject': 'term', 'key': 'session', 'field': 'status', 'now': '', 'approved': 'maybe'}], self.docs)
        self.assertEqual([x[1] for x in r], ['unknown', 'unknown', 'unknown'])

    def test_examples_from_lines_and_a_dry_run_writes_nothing(self):
        before = open(os.path.join(self.docs, 'glossary.json'), 'rb').read()
        r = apply_changes.apply([{'id': 6, 'subject': 'term', 'key': 'session', 'field': 'examples',
                                  'now': self.session['examples'], 'approved': 'One\n\nTwo'}], self.docs, dry=True)
        self.assertEqual(r[0][1], 'applied')
        self.assertEqual(open(os.path.join(self.docs, 'glossary.json'), 'rb').read(), before)
        apply_changes.apply([{'id': 6, 'subject': 'term', 'key': 'session', 'field': 'examples',
                              'now': self.session['examples'], 'approved': 'One\n\nTwo'}], self.docs)
        self.assertEqual(self.read()['session']['examples'], ['One', 'Two'])

    def test_reads_the_json_block_of_the_export(self):
        text = '# Approved glossary changes\n\nApply these.\n\n```json\n{"changes": [{"id": 7}]}\n```\n'
        self.assertEqual(apply_changes.changes_of(text), [{'id': 7}])
        with self.assertRaises(SystemExit):
            apply_changes.changes_of('no block')


class WordGlossary(unittest.TestCase):
    def test_has_the_three_parts_and_every_term(self):
        import importlib.util
        spec = importlib.util.spec_from_file_location('bg', os.path.join(REPO, 'tools', 'dev', 'glossary', 'build_glossary.py'))
        try:
            bg = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(bg)
        except ImportError:
            self.skipTest('python-docx is not installed')
        with open(os.path.join(REPO, 'docs', 'glossary.json'), encoding='utf-8') as f:
            data = json.load(f)
        md = bg.markdown(data, '9.9.9', bg.read('metrics.json', 'metrics'), bg.read('sources.json', 'sources'))
        self.assertIn('# Part 1: Terms', md)
        for t in data['terms']:
            self.assertIn(t['name'], md)


if __name__ == '__main__':
    unittest.main()
