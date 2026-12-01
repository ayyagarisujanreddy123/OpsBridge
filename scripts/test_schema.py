"""SQLite DDL contract checks extracted from the C# repository source.

This validates SQL schema syntax independently; it does not compile or execute C#.
"""
import re
import sqlite3
import unittest
from pathlib import Path

CS_SOURCE = Path(__file__).resolve().parents[1] / 'backend' / 'CaseRepository.cs'


class SchemaContractTests(unittest.TestCase):
    def setUp(self):
        source = CS_SOURCE.read_text()
        match = re.search(r'command\.CommandText\s*=\s*"""(.*?)"""\s*;', source, re.S)
        if not match:
            raise AssertionError('Cannot find SQLite schema in C# source')
        self.conn = sqlite3.connect(':memory:')
        self.conn.executescript(match.group(1).replace('PRAGMA journal_mode=WAL;', ''))

    def tearDown(self):
        self.conn.close()

    def test_required_tables_exist(self):
        names = {r[0] for r in self.conn.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        self.assertIn('items', names)
        self.assertIn('audit_entries', names)

    def test_unique_source_identity_ignores_case(self):
        values = ('abc', 'Task', 'CRM', 'EXT-1', 'normal', 'general', 'new', '2026-12-01T10:00:00Z', '2026-12-01T10:00:00Z')
        self.conn.execute('INSERT INTO items(id,title,source_system,external_id,priority,category,status,created_at,updated_at) VALUES(?,?,?,?,?,?,?,?,?)', values)
        with self.assertRaises(sqlite3.IntegrityError):
            self.conn.execute('INSERT INTO items(id,title,source_system,external_id,priority,category,status,created_at,updated_at) VALUES(?,?,?,?,?,?,?,?,?)', ('def', 'Task', 'crm', 'ext-1', *values[4:]))

    def test_audit_entry_requires_existing_item(self):
        self.conn.execute('PRAGMA foreign_keys=ON')
        with self.assertRaises(sqlite3.IntegrityError):
            self.conn.execute("INSERT INTO audit_entries(item_id,event_type,occurred_at) VALUES('not-exist','created','2026-12-01T10:00:00Z')")


if __name__ == '__main__':
    unittest.main()
