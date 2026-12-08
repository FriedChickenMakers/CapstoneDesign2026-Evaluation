import secrets
import sqlite3
import tempfile
import unittest
import uuid
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from server import study
from server.maintenance import maintain
from server.service import ApiError, EventService
from server.tests.test_app_sessions import NOW, visit
from server.tests.test_extended_telemetry import metadata


class RollingStudyTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.path = self.root / "test.sqlite"
        self.now = NOW
        self.tokens = [secrets.token_hex(32) for _ in range(4)]
        self.enrollments = {t: uuid.uuid4().hex for t in self.tokens}
        self.service = self.new_service()
        self.db = sqlite3.connect(self.path)
        self.addCleanup(self.db.close)
        self.collection = uuid.uuid4().hex
        self.build = ("test-release", "test-release-build")

    def new_service(self):
        return EventService(self.path, self.enrollments, study_enabled=True, clock=lambda: self.now / 1000)

    def start(self, population="eligible-installs"):
        return study.configure_rolling(self.db, "test-roll", self.now, [self.build], population, self.now)

    def code(self, i, service=None):
        return (service or self.service).handle("GET", "/participant/code", "Bearer " + self.tokens[i])

    def record(self, i, *, offset=0, build=None, qa=False, dataset="live"):
        entry = dict(visit(self.now + offset), app_version=self.build[0], dataset=dataset,
                     telemetry=dict(metadata(qa), build_id=build or self.build[1]))
        body = dict(schema_version=2, consent_version=2, collection_id=self.collection, dropped_attempts=0,
                    expired_events=0, storage_error=False, events=[entry])
        self.service.handle("POST", "/measurements/batch", "Bearer " + self.tokens[i], body)

    def test_existing_and_new_enrollment_have_individual_clocks_and_stable_leases(self):
        self.code(0)
        self.record(0)
        self.start()
        self.assertEqual(study.assign_existing(self.db, "test-roll", self.now)["new_assignments"], 1)
        self.assertEqual(study.assign_existing(self.db, "test-roll", self.now)["new_assignments"], 0)
        first = self.code(0)["study"]
        self.assertEqual((first["starts_utc_ms"], first["ends_utc_ms"]), (NOW, NOW + 14 * study.DAY))
        self.now += 13 * study.DAY
        self.assertNotIn("study", self.code(1))
        self.record(1)
        # Different service objects are intentionally not protected by the same Python lock.
        servers = [self.new_service() for _ in range(4)]
        with ThreadPoolExecutor(max_workers=4) as pool:
            grants = list(pool.map(lambda service: self.code(1, service)["study"], servers))
        self.assertTrue(all(g == grants[0] for g in grants))
        self.assertEqual((grants[0]["starts_utc_ms"], grants[0]["ends_utc_ms"]),
                         (self.now, self.now + 14 * study.DAY))
        self.assertEqual(self.db.execute("SELECT count(*) FROM study_assignments").fetchone()[0], 2)
        self.assertNotEqual(first["arm"], grants[0]["arm"])
        self.now += study.DAY
        self.record(2)
        self.assertNotIn("study", self.code(2))
        self.assertNotIn("study", self.code(0))
        self.assertEqual(self.code(1)["study"], grants[0])
        self.now = grants[0]["ends_utc_ms"]
        self.assertNotIn("study", self.code(1))

    def test_reject_legacy_debug_synthetic_and_unverified_latest_visits(self):
        self.start()
        self.record(0, offset=-100, qa=True)
        self.record(1, offset=-100, dataset="synthetic")
        self.record(2, offset=-100)
        self.record(3)
        self.record(0)
        self.record(1)
        self.record(2, build="unknown")
        self.record(3, build="conflicting-build")  # identical latest time
        for i in range(4):
            self.assertNotIn("study", self.code(i))
        self.now += 1
        self.record(2)
        self.service.study_enabled = False
        self.assertNotIn("study", self.code(2))
        self.service.study_enabled = True
        self.assertIn("study", self.code(2))
        self.now += 15 * study.DAY
        self.assertFalse(study.eligible_build(self.db, self.enrollments[self.tokens[2]], self.now, [list(self.build)]))

    def test_approval_and_withdrawal_scrub_live_and_managed_snapshots(self):
        self.start("approved-codes")
        self.record(0)
        code = self.code(0)
        self.assertNotIn("study", code)
        with self.assertRaises(ValueError):
            study.approve_codes(self.db, "test-roll", [code["participant_code"], "invalid"], self.now)
        self.assertEqual(self.db.execute("SELECT count(*) FROM study_approvals").fetchone()[0], 0)
        study.approve_codes(self.db, "test-roll", [code["participant_code"]], self.now)
        self.assertIn("study", self.code(0))
        backup = self.root / "backup"
        maintain(self.path, backup, now=self.now / 1000)
        self.service.handle("DELETE", "/participant", "Bearer " + self.tokens[0])
        with self.assertRaises(ApiError): self.code(0)
        maintain(self.path, backup, now=self.now / 1000)
        with sqlite3.connect(next(backup.glob("*.sqlite"))) as saved:
            for db in (saved, self.db):
                for table in ("study_approvals", "study_assignments"):
                    self.assertEqual(db.execute("SELECT count(*) FROM " + table).fetchone()[0], 0)

    def test_survey_pilot_accepts_debug_history_after_verified_release_visit(self):
        pilot = "personalization-rolling-20261125"
        study.configure_rolling(self.db, pilot, self.now, [self.build], "approved-codes", self.now)
        codes = [self.code(i)["participant_code"] for i in range(4)]
        study.approve_codes(self.db, pilot, codes[:3], self.now)
        for i in (0, 3):
            self.record(i, offset=-200, qa=True, dataset="synthetic")
            self.record(i, offset=-100, qa=True)
            self.record(i)
        self.record(1, offset=-100)
        self.record(1, qa=True)  # Latest actual visit is currently debug.
        self.record(2, offset=-100, dataset="synthetic")
        self.record(2)
        self.assertEqual(study.assign_existing(self.db, pilot, self.now)["new_assignments"], 1)
        grant = self.code(0)["study"]
        for i in (1, 2, 3):
            self.assertNotIn("study", self.code(i))
        self.now += 1
        self.record(1)
        self.assertIn("study", self.code(1))
        self.assertEqual(self.code(0)["study"], grant)

    def test_other_approved_code_study_keeps_its_original_debug_rule(self):
        self.start("approved-codes")
        study.approve_codes(self.db, "test-roll", [self.code(0)["participant_code"]], self.now)
        self.record(0, offset=-100, qa=True)
        self.record(0)
        self.assertNotIn("study", self.code(0))

    def test_overlaps_include_followup_tail_and_never_reset_seed(self):
        start = self.start()
        for when in (NOW, NOW + 20 * study.DAY):
            with self.assertRaises(ValueError):
                study.configure_rolling(self.db, "other", when, [self.build], "eligible-installs", NOW)
        study.configure_rolling(self.db, "other", start["last_followup_ends_utc_ms"],
                                [self.build], "eligible-installs", NOW)

    def test_initial_batch_balances_pairs_and_withdrawal_does_not_reuse_slots(self):
        self.start()
        for i in range(3):
            self.code(i)
            self.record(i)
        self.assertEqual(study.assign_existing(self.db, "test-roll", self.now)["new_assignments"], 3)
        pairs = self.db.execute("SELECT pair_number,count(distinct arm) FROM study_assignments GROUP BY pair_number").fetchall()
        self.assertEqual(pairs, [(1, 2), (2, 1)])
        last, prior_arm = self.db.execute("SELECT subject,arm FROM study_assignments WHERE pair_number=2").fetchone()
        token = next(t for t in self.tokens if self.enrollments[t] == last)
        self.service.handle("DELETE", "/participant", "Bearer " + token)
        self.record(3)
        self.assertNotEqual(self.code(3)["study"]["arm"], prior_arm)
        self.assertEqual(self.db.execute("SELECT next_position FROM rolling_studies").fetchone()[0], 4)
