"""Synthetic identities only; exercise the real authenticated service and SQLite."""
import concurrent.futures
from pathlib import Path
import secrets
import sqlite3
import tempfile
import threading
import unittest
from unittest.mock import patch
import uuid

from server.service import ApiError, EventService
from server.maintenance import maintain


class ParticipantCodeTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.path = Path(self.temp.name) / "events.sqlite"
        self.token = secrets.token_hex(32)
        self.subject = uuid.uuid4().hex
        self.manual = {self.token: self.subject}
        self.now = 1800000000
        self.service = self.new_service()

    def new_service(self):
        return EventService(self.path, self.manual, clock=lambda: self.now)

    def get(self, service=None, token=None):
        return (service or self.service).handle("GET", "/participant/code", "Bearer " + (token or self.token))

    def test_same_identity_gets_stable_public_code_across_restarts(self):
        code = self.get()
        self.assertRegex(code["participant_code"], r"^[2-9A-HJ-NP-Z]{4}$")
        self.assertEqual(set(code), {"participant_code"})
        self.assertEqual(code, self.get(self.new_service()))
        with sqlite3.connect(self.path) as db:
            self.assertEqual(db.execute("SELECT subject FROM participant_codes").fetchone()[0], self.subject)

    def test_missing_and_short_code_bearer_are_not_authorization(self):
        code = self.get()["participant_code"]
        for auth in (None, "Bearer " + code, "Bearer " + secrets.token_hex(32)):
            with self.assertRaises(ApiError) as caught:
                self.service.handle("GET", "/participant/code", auth)
            self.assertEqual(caught.exception.status, 401)

    def test_collision_retries_without_reassigning_other_identity(self):
        with sqlite3.connect(self.path) as db:
            db.execute("INSERT INTO participant_codes VALUES ('AAAA',?)", (uuid.uuid4().hex,))
        with patch("server.participant_codes.secrets.choice", side_effect=list("AAAABBBB")):
            self.assertEqual(self.get(), {"participant_code": "BBBB"})
        with sqlite3.connect(self.path) as db:
            self.assertEqual(db.execute("SELECT COUNT(*) FROM participant_codes").fetchone()[0], 2)

    def test_concurrent_same_identity_is_one_allocation(self):
        services = [self.new_service() for _ in range(6)]
        barrier = threading.Barrier(6)
        def work(service):
            barrier.wait(timeout=5)
            return self.get(service)["participant_code"]
        with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
            self.assertEqual(len(set(pool.map(work, services))), 1)
        with sqlite3.connect(self.path) as db:
            self.assertEqual(db.execute("SELECT COUNT(*) FROM participant_codes").fetchone()[0], 1)

    def test_concurrent_distinct_identities_have_unique_codes(self):
        tokens = [secrets.token_hex(32) for _ in range(20)]
        self.manual.update({t: uuid.uuid4().hex for t in tokens})
        services = [self.new_service() for _ in tokens]
        with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
            codes = list(pool.map(lambda pair: self.get(pair[0], pair[1])["participant_code"], zip(services, tokens)))
        self.assertEqual(len(set(codes)), len(tokens))

    def test_withdrawal_erases_mapping_but_never_reuses_code(self):
        with patch("server.participant_codes.secrets.choice", return_value="A"):
            self.assertEqual(self.get()["participant_code"], "AAAA")
        self.service.handle("DELETE", "/participant", "Bearer " + self.token)
        with self.assertRaises(ApiError) as caught:
            self.get()
        self.assertEqual(caught.exception.status, 403)
        with sqlite3.connect(self.path) as db:
            self.assertEqual(db.execute("SELECT code,subject FROM participant_codes").fetchall(), [("AAAA", None)])
        other = secrets.token_hex(32)
        self.manual[other] = uuid.uuid4().hex
        with patch("server.participant_codes.secrets.choice", side_effect=list("AAAABBBB")):
            self.assertEqual(self.get(self.new_service(), other)["participant_code"], "BBBB")

    def test_exhausted_random_retries_return_retryable_error_without_mapping(self):
        with sqlite3.connect(self.path) as db:
            db.execute("INSERT INTO participant_codes VALUES ('AAAA',NULL)")
        with patch("server.participant_codes.secrets.choice", return_value="A"):
            with self.assertRaises(ApiError) as caught:
                self.get()
        self.assertEqual((caught.exception.status, caught.exception.retry_after), (503, 60))
        with sqlite3.connect(self.path) as db:
            self.assertIsNone(db.execute("SELECT code FROM participant_codes WHERE subject=?", (self.subject,)).fetchone())

    def test_automatic_enrollment_and_legacy_manual_both_work(self):
        key, token = secrets.token_hex(32), secrets.token_hex(32)
        service = EventService(self.path, self.manual, enrollment_key=key, clock=lambda: self.now)
        self.assertEqual(service.handle("POST", "/enrollments", None,
                         {"token": token, "app_version": "synthetic-code-test"}, enrollment_key=key), {"registered": True})
        self.assertNotEqual(self.get(service, token), self.get(service))

    def test_managed_backups_scrub_withdrawn_code_links(self):
        code = self.get()["participant_code"]
        directory = Path(self.temp.name) / "backups"
        maintain(self.path, directory, now=self.now)
        self.service.handle("DELETE", "/participant", "Bearer " + self.token)
        maintain(self.path, directory, now=self.now + 1)
        with sqlite3.connect(next(directory.glob("qa-daily-*.sqlite"))) as db:
            self.assertEqual(db.execute("SELECT subject FROM participant_codes WHERE code=?", (code,)).fetchone(), (None,))


if __name__ == "__main__":
    unittest.main()
