"""Synthetic Android process-exit records and compatibility with the existing outbox."""
import copy
import json
import unittest

from server.analyze_measurements import analyze
from server.measurements import validate
from server.service import ApiError
from server.tests import test_measurements as fixture
from server.tests.test_extended_telemetry import activity, metadata


def process_exit(qa=False):
    item = fixture.event("app_process_exit", fixture.NOW - 500)
    item.update(notification_id="", session_key="", elapsed_ms=-1, boot_count=-1,
                utc_offset_minutes=0, scheduled_utc_ms=0, policy_id="none",
                preferred_minute=-1, effective_minute=-1, learned_samples=0,
                telemetry=dict(metadata(qa), visit_id=""),
                details=dict(exit_reason="native_crash", process_role="main", status=11,
                             device_model="SM-S938N"))
    return item


class ProcessExitTests(unittest.TestCase):
    setUp = fixture.MeasurementTests.setUp
    body = fixture.MeasurementTests.body
    post = fixture.MeasurementTests.post

    def test_capability_is_opt_in_and_queued_batches_can_drain(self):
        lookup = lambda: self.service.handle("GET", "/participant/code", self.auth)
        original = lookup()
        self.assertNotIn("process_exit_v1", original)
        self.service.process_exit_enabled = True
        self.assertEqual(lookup(), dict(original, process_exit_v1=True))
        item = process_exit()
        ordinary = dict(activity(), dataset="synthetic")
        batch = dict(self.body([ordinary, item]), schema_version=2)
        first = self.post(batch)
        self.service.process_exit_enabled = False
        self.assertEqual(self.post(batch), first)
        with self.service.connect() as db:
            self.assertEqual(db.execute("SELECT count(*) FROM measurement_receipts").fetchone(), (2,))

    def test_required_fields_and_anonymous_diagnostic_payload(self):
        original = process_exit()
        self.assertTrue(validate(original, fixture.NOW))
        for field, value in (("stack_trace", "sample stack"), ("status", False),
                             ("process_role", []), ("device_model", "has spaces"),
                             ("exit_reason", "user_requested")):
            with self.subTest(field=field):
                malformed = copy.deepcopy(original)
                malformed["details"][field] = value
                self.assertFalse(validate(malformed, fixture.NOW))
                with self.assertRaises(ApiError):
                    self.post(self.body([original, malformed]))
        with self.service.connect() as db:
            self.assertEqual(db.execute("SELECT count(*) FROM measurements").fetchone(), (0,))

    def test_historical_unknown_and_qa_are_separate_in_summary(self):
        recorded = process_exit()
        qa = process_exit(True)
        debug = process_exit()
        debug["telemetry"]["debug"] = True
        unknown = process_exit()
        unknown["app_version"] = "unknown"
        unknown["telemetry"].update(classified=False, os_api=0, build_id="unknown")
        self.post(dict(self.body([recorded, qa, debug, unknown]), schema_version=2))
        with self.service.connect() as db:
            records = [(s, c, json.loads(p)) for s, c, p in db.execute(
                "SELECT subject,collection_id,payload FROM measurements")]
        for cohort, expected in (("all", {"participant", "qa", "debug", "legacy"}),
                                 ("participant", {"participant"}),
                                 ("qa", {"qa"}), ("legacy", {"legacy"})):
            with self.subTest(cohort=cohort):
                result, _ = analyze(records, {}, fixture.NOW, "synthetic", cohort=cohort)
                self.assertEqual({g["cohort"] for g in result["process_exits"]["groups"]}, expected)
