"""Python contract tests; these run without .NET, Docker, credentials, or a network."""
import io
import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
from urllib.error import HTTPError

from reconcile import check_items, compare_source, identity
from sync_source import load_source, run_import, send_batch


class FakeResponse(io.BytesIO):
    def __enter__(self):
        return self
    def __exit__(self, exc_type, exc, tb):
        self.close()


class PipelineTests(unittest.TestCase):
    def test_case_insensitive_source_identity(self):
        self.assertEqual(identity({"sourceSystem": " CRM ", "externalId": " Req-01 "}),
                         ("crm", "req-01"))

    def test_valid_rows_have_no_issues(self):
        rows = [{"id": "1", "title": "Investigate", "sourceSystem": "crm",
                 "externalId": "AB-1", "status": "new"}]
        self.assertEqual(check_items(rows), [])

    def test_finds_duplicate_status_and_title_issues(self):
        rows = [
            {"id": "1", "title": "Good", "sourceSystem": "crm", "externalId": "X", "status": "wrong"},
            {"id": "2", "title": "", "sourceSystem": "CRM", "externalId": "x", "status": "new"},
        ]
        self.assertEqual(len(check_items(rows)), 3)

    def test_reconciliation_detects_missing_import(self):
        expected = [{"sourceSystem": "crm", "externalId": "R-101"}]
        self.assertIn("missing imported record", compare_source(expected, [])[0])

    def test_reconciliation_allows_progressed_status(self):
        expected = [{"sourceSystem": "crm", "externalId": "R-101"}]
        actual = [{"id": "a", "title": "Resolved", "status": "completed",
                   "sourceSystem": "CRM", "externalId": "r-101"}]
        self.assertEqual(compare_source(expected, actual), [])

    def test_fixture_loader_rejects_missing_identity(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "items.json"
            path.write_text(json.dumps([{"title": "Missing ID", "sourceSystem": "crm"}]))
            with self.assertRaisesRegex(ValueError, "externalId"):
                load_source(path)

    def test_fixture_loader_discards_unexpected_fields(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "items.json"
            path.write_text(json.dumps([{"title": "Case", "sourceSystem": "crm", "externalId": "A",
                                         "unexpected": "value"}]))
            rows = load_source(path)
            self.assertNotIn("unexpected", rows[0])

    @patch("sync_source.request.urlopen")
    def test_api_payload_and_key(self, fake_urlopen):
        fake_urlopen.return_value = FakeResponse(b'{"received":1,"created":1,"existing":0}')
        result = send_batch("http://127.0.0.1:5000", "private-test-key", [{"title": "test"}])
        req = fake_urlopen.call_args.args[0]
        self.assertEqual(req.get_method(), "POST")
        self.assertEqual(req.get_header("X-api-key"), "private-test-key")
        self.assertEqual(result["created"], 1)

    def test_import_requires_key(self):
        with self.assertRaisesRegex(ValueError, "OPSBRIDGE_INGEST_KEY"):
            send_batch("http://localhost:5000", "", [{"title": "test"}])

    @patch("sync_source.send_batch")
    def test_multi_batch_import_accumulates_results(self, fake_send):
        fake_send.side_effect = [
            {"received": 2, "created": 2, "existing": 0},
            {"received": 1, "created": 0, "existing": 1},
        ]
        result = run_import("http://localhost:5000", "key", [{}, {}, {}], batch_size=2)
        self.assertEqual(result, {"received": 3, "created": 2, "existing": 1})
        self.assertEqual(fake_send.call_count, 2)

    @patch("sync_source.time.sleep")
    @patch("sync_source.request.urlopen")
    def test_transient_http_error_retries(self, fake_urlopen, fake_sleep):
        fake_urlopen.side_effect = [
            HTTPError("url", 503, "Unavailable", {}, None),
            FakeResponse(b'{"received":1,"created":1,"existing":0}'),
        ]
        out = send_batch("http://localhost:5000", "key", [{"title": "foo"}], retries=1)
        self.assertEqual(out["created"], 1)
        fake_sleep.assert_called_once()

    @patch("sync_source.request.urlopen")
    def test_auth_failure_does_not_retry(self, fake_urlopen):
        fake_urlopen.side_effect = HTTPError("url", 401, "Unauthorized", {}, None)
        with self.assertRaises(HTTPError):
            send_batch("http://localhost:5000", "wrong", [{"title": "foo"}])
        fake_urlopen.assert_called_once()


if __name__ == "__main__":
    unittest.main()
