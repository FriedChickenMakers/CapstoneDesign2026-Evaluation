"""Read-only beta analytics. Tests use synthetic records exclusively."""
import base64
from contextlib import closing
import hashlib
from http.client import HTTPConnection
from http.server import ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import secrets
import sqlite3
import tempfile
import threading
import unittest

from server import analytics as a, analytics_demo as demo, analytics_service as service

NOW = demo.AS_OF


class MetricsTests(unittest.TestCase):
    def setUp(self):
        self.db = demo.sample_database()
        self.addCleanup(self.db.close)
        self.db.execute("PRAGMA query_only=OFF")
        self.key = b"synthetic-alias-test-key"
        self.people = a.roster(self.db, self.key)
        self.alias, self.person = next(iter(self.people.items()))

    def visit(self, at, name, *, received=None, kind="app_session_started", session="new-session",
              dataset="live", classified=True, qa=False, debug=False, arm=None):
        subject, my_arm, _ = self.person
        event = dict(kind=kind, session_key=session, occurred_utc_ms=at, dataset=dataset,
                     activity_id="private-text-never-publish", telemetry=dict(
                         version=3, study_id=a.STUDY, study_arm=arm or my_arm,
                         classified=classified, qa=qa, debug=debug))
        self.db.execute("INSERT INTO measurements VALUES(?,?,?,?,?)",
                        (subject, name, "fixture", at, json.dumps(event)))
        self.db.execute("INSERT INTO measurement_receipts VALUES(?,?,?)",
                        (subject, name, at if received is None else received))

    def totals(self, days=7):
        return a.participant(self.db, self.person, NOW, days)["totals"]["visits"]

    def test_only_approved_active_subjects_and_nonreversible_names(self):
        self.assertEqual(16, len(self.alias))
        self.assertEqual(self.people, a.roster(self.db, self.key))
        self.assertNotIn(self.alias, a.roster(self.db, b"another-test"))
        self.db.execute("INSERT INTO revoked VALUES(?)", (self.person[0],))
        self.db.execute("INSERT INTO study_approvals VALUES(?,?)", ("other-study", "outside"))
        self.assertEqual(3, len(a.roster(self.db, self.key)))
        self.assertNotIn(self.alias, a.roster(self.db, self.key))

    def test_visits_count_once_filter_at_occurrence_and_receipt(self):
        initial = self.totals()
        boundary = a.clock_day(NOW) - a.timedelta(days=6)
        midnight = int(a.datetime.combine(boundary, a.datetime.min.time(), a.KST).timestamp()*1000)
        self.visit(midnight-1, "prior", session="earlier")
        self.visit(midnight, "normal")
        self.visit(midnight+1, "tag", kind="study_app_session_started")
        self.visit(NOW+1, "future", session="future", received=NOW-1)
        self.visit(NOW+a.DAY, "next-day", session="next-day", received=NOW-1)
        self.visit(NOW-99, "delayed", session="delayed", received=NOW+1)
        self.assertEqual(initial+1, self.totals())

    def test_mixed_debug_qa_unclassified_and_wrong_arm_excluded(self):
        initial = self.totals()
        self.visit(NOW-1200, "mixed")
        self.visit(NOW-1100, "debug", debug=True)
        self.visit(NOW-1000, "unclassified", classified=False, session="x")
        self.visit(NOW-900, "wrong", arm="not-assigned", session="w")
        self.visit(NOW-800, "qa", qa=True, session="q")
        self.visit(NOW-700, "clean", session="clean")
        self.visit(NOW-600, "synthetic", dataset="synthetic", session="clean")
        self.assertEqual(initial+1, self.totals())
        self.assertEqual("", a.short_activity({"activity_id": "private-text-never-publish"}))

    def test_cross_midnight_tagged_copy_stays_on_original_visit_day(self):
        first_day = a.clock_day(NOW) - a.timedelta(days=6)
        midnight = int(a.datetime.combine(first_day, a.datetime.min.time(), a.KST).timestamp()*1000)
        before = {n: self.totals(n) for n in (7, 14)}
        self.visit(midnight-1, "prior-visit", session="cross-midnight")
        self.visit(midnight+1, "tagged-copy", kind="study_app_session_started", session="cross-midnight")
        self.assertEqual(before[7], self.totals(7))
        self.assertEqual(before[14]+1, self.totals(14))

    def test_overview_window_is_applied_to_the_first_foreground_entry(self):
        self.db.execute("DELETE FROM measurements WHERE subject=?", (self.person[0],))
        others = a.overview(self.db, self.people, NOW)[0]["visited"]
        self.visit(NOW-90*a.DAY-1, "old")
        self.visit(NOW-90*a.DAY+1, "echo", kind="study_app_session_started")
        self.assertEqual(others, a.overview(self.db, self.people, NOW)[0]["visited"])
        self.visit(NOW-90*a.DAY, "fresh", session="another-visit")
        self.assertEqual(others+1, a.overview(self.db, self.people, NOW)[0]["visited"])

    def test_repeated_mission_completion_counts_one_session(self):
        baseline = a.participant(self.db, self.person, NOW, 7)["totals"]["activity_completed"]
        self.visit(NOW-80, "complete", kind="activity_completed", session="completed-mission")
        self.visit(NOW-70, "repeat", kind="activity_completed", session="completed-mission")
        self.assertEqual(baseline+1, a.participant(self.db, self.person, NOW, 7)["totals"]["activity_completed"])

    def test_unknown_context_version_cannot_become_an_ordinary_visit(self):
        baseline = self.totals()
        self.visit(NOW-10, "unknown-version")
        self.db.execute("""UPDATE measurements SET payload=json_set(payload,'$.telemetry.version',4)
                           WHERE subject=? AND event_id='unknown-version'""", (self.person[0],))
        self.assertEqual(baseline, self.totals())

    def test_recommendations_linked_and_maturity_keeps_grace_separate(self):
        counts, arms = a.overview(self.db, self.people, NOW)
        self.assertEqual([4, 4, 4, 4, 2, 1, 1, 1],
                         [counts[k] for k in ("matched","visited","applied","assigned","tracking","grace","mature","returned")])
        self.assertEqual((17, 13, 13), tuple(arms["control"][k] for k in ("shown","selected","started")))
        subject = self.person[0]
        event_id, raw = self.db.execute(
            "SELECT event_id,payload FROM measurements WHERE subject=? AND payload LIKE ? LIMIT 1",
            (subject, '%"kind": "focus_recommendation_started"%')).fetchone()
        parsed = json.loads(raw)
        parsed["session_key"] = "different-session"
        self.db.execute("UPDATE measurements SET payload=? WHERE subject=? AND event_id=?",
                        (json.dumps(parsed), subject, event_id))
        revised = a.overview(self.db, self.people, NOW)[1]
        self.assertEqual((17, 13, 12), tuple(revised["control"][k] for k in ("shown","selected","started")))

    def test_notification_validation_uses_real_post_matching_clock_and_earliest_valid_click(self):
        post = dict(kind="notification_post_accepted", occurred_utc_ms=NOW-600000, elapsed_ms=15000,
                    boot_count=2, policy_id="daily-fixture", scheduled_utc_ms=NOW-606000,
                    preferred_minute=500, effective_minute=510, learned_samples=3)
        late = dict(post, kind="notification_opened", elapsed_ms=76500, occurred_utc_ms=NOW-538500)
        invalid = dict(late, effective_minute=700)
        rebooted = dict(late, boot_count=3)
        clock_changed = dict(late, occurred_utc_ms=NOW-1000)
        for bad in (invalid, rebooted, clock_changed):
            row = a.notification_row([post, bad])
            self.assertIsNone(row["delay"])
            self.assertIsNone(row["clicked"])
        self.assertEqual(61500, a.notification_row([post, rebooted, late])["delay"])
        self.assertIsNone(a.notification_row([late])["posted"])
        self.assertIsNone(a.notification_row([post, post, late])["posted"])
        self.assertEqual("게시 차단", a.notification_row([dict(post, kind="notification_blocked")])["status"])

    def test_notification_tolerates_small_backward_wall_correction_and_uses_first_monotonic_click(self):
        post = dict(kind="notification_post_accepted", occurred_utc_ms=NOW-20000, elapsed_ms=10000,
                    boot_count=2, policy_id="daily-test", scheduled_utc_ms=NOW-30000,
                    preferred_minute=500, effective_minute=510, learned_samples=2)
        early = dict(post, kind="notification_opened", elapsed_ms=10500, occurred_utc_ms=NOW-20200)
        later = dict(early, elapsed_ms=11200, occurred_utc_ms=NOW-21000)
        row = a.notification_row([later, early, post])
        self.assertEqual((early["occurred_utc_ms"], 500), (row["clicked"], row["delay"]))
        wall_jump = dict(early, occurred_utc_ms=NOW-200000)
        self.assertIsNone(a.notification_row([post, wall_jump])["delay"])
        missing_clock = dict(early)
        del missing_clock["elapsed_ms"]
        self.assertIsNone(a.notification_row([post, missing_clock])["delay"])

    def test_notification_response_window_includes_unclicked_and_excludes_old_late_clicked(self):
        subject, arm, _ = self.person
        self.db.execute("DELETE FROM measurements WHERE subject=?", (subject,))
        first_day = a.clock_day(NOW) - a.timedelta(days=6)
        window = int(a.datetime.combine(first_day, a.datetime.min.time(), a.KST).timestamp()*1000)
        def alarm(name, at, kind):
            event_id = name + "-" + kind
            ev = dict(kind="notification_"+kind, occurred_utc_ms=at, scheduled_utc_ms=window,
                      elapsed_ms=at-window+6*a.DAY, boot_count=1, policy_id="daily-test",
                      notification_id=name, preferred_minute=700, effective_minute=690, learned_samples=1,
                      telemetry=dict(version=3, classified=True, debug=False, qa=False, study_id=a.STUDY, study_arm=arm),
                      dataset="live")
            self.db.execute("INSERT INTO measurements VALUES(?,?,?,?,?)", (subject,event_id,"fixture",at,json.dumps(ev)))
            self.db.execute("INSERT INTO measurement_receipts VALUES(?,?,?)", (subject,event_id,at+1))
        for name in ("old-unclicked","old-clicked"):
            alarm(name, window-5*a.DAY, "post_accepted")
        alarm("old-clicked", window+3600000, "opened")
        alarm("new-clicked", window, "post_accepted")
        alarm("new-clicked", window+10000, "opened")
        alarm("new-unclicked", window+a.DAY, "post_accepted")
        alarm("blocked", window+2*a.DAY, "blocked")
        result = a.participant(self.db, self.person, NOW, 7)
        self.assertEqual(3, len(result["alarms"]))
        self.assertEqual(2, sum(r["posted"] is not None for r in result["alarms"]))
        self.assertEqual([10000], [r["delay"] for r in result["alarms"] if r["delay"] is not None])
        self.assertEqual(10000, result["median_delay"])

    def test_unknown_is_reported_by_original_arm_with_mature_denominator(self):
        subject, _, start = self.person
        self.db.execute("DELETE FROM measurement_quality WHERE subject=?", (subject,))
        self.db.execute("DELETE FROM measurements WHERE subject=? AND occurred>=?", (subject, start+7*a.DAY))
        counts, arms = a.overview(self.db, self.people, NOW)
        self.assertEqual((1, 0, 1), tuple(arms["control"][k] for k in ("mature","returned","unknown")))
        self.assertEqual(1, counts["unknown"])
        self.assertEqual(0, arms["personalized"]["unknown"])

    def test_malformed_stage_cannot_cancel_linked_lifecycle(self):
        base = dict(decision_id="one", policy_id="test", reason="rotation", recommended_activity_id="walk",
                    activity_id="walk", session_key="practice")
        def stage(name, at):
            return dict(base, kind="focus_recommendation_"+name, occurred_utc_ms=at)
        shown, choice, start = stage("shown", 10), stage("selected", 20), stage("started", 30)
        bad_choice = dict(choice)
        del bad_choice["reason"]
        wrong_session = dict(start, session_key="other")
        cases = [([shown, bad_choice], (1,0,0)), ([shown, choice, bad_choice, start], (1,1,1)),
                 ([shown, choice, wrong_session], (1,1,0)),
                 ([shown, choice, dict(choice, reason="wrong-snapshot"), start], (1,1,1))]
        for rows, expected in cases:
            counts = a.observed_recommendations(("one", e) for e in rows)
            self.assertEqual(expected, tuple(counts[k] for k in ("shown", "selected", "started")))


class HttpTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.file = Path(self.directory.name)/"measurements.sqlite"
        with closing(demo.sample_database()) as db, closing(sqlite3.connect(self.file)) as out:
            db.backup(out)
        self.digest = hashlib.sha256(self.file.read_bytes()).digest()
        self.password = secrets.token_urlsafe(32).encode()
        self.auth = "Basic " + base64.b64encode(b"admin:" + self.password).decode()
        handler = service.build_handler(self.file, self.password, fixed_time=NOW)
        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), handler)
        self.thread = threading.Thread(target=self.httpd.serve_forever, kwargs={"poll_interval": .02})
        self.thread.start()
        self.addCleanup(self.stop)

    def stop(self):
        self.httpd.shutdown()
        self.thread.join(2)
        self.httpd.server_close()

    def request(self, path, auth=True, method="GET"):
        with closing(HTTPConnection(*self.httpd.server_address, timeout=4)) as conn:
            conn.request(method, path, headers={"Authorization": self.auth} if auth else {})
            reply = conn.getresponse()
            return reply.status, dict(reply.getheaders()), reply.read().decode()

    def test_no_access_without_auth_including_styles_and_no_mutation(self):
        for path in ("/", "/analytics/site.css", "/analytics/?id=foo"):
            status, headers, body = self.request(path, auth=False)
            self.assertEqual(401, status)
            self.assertIn("WWW-Authenticate", headers)
            self.assertNotIn("fixture", body)
        self.assertEqual(501, self.request("/", method="POST")[0])
        self.assertEqual(400, self.request("/analytics/?days=100")[0])
        self.assertEqual(400, self.request("/analytics/?id=x&id=y")[0])
        self.assertEqual(404, self.request("/analytics/?id=unapproved")[0])
        self.assertEqual(self.digest, hashlib.sha256(self.file.read_bytes()).digest())

    def test_authenticated_directory_drilldown_paging_and_no_private_payloads(self):
        status, headers, landing = self.request("/analytics/")
        self.assertEqual(200, status)
        self.assertEqual("no-store", headers["Cache-Control"])
        self.assertIn("frame-ancestors 'none'", headers["Content-Security-Policy"])
        self.assertNotIn("시연용 합성", landing)
        directory = self.request("/analytics/?page=people")[2]
        aliases = re.findall(r'href="/analytics/\?id=([0-9a-f]{16})"', directory)
        self.assertEqual(4, len(aliases))
        for days in (7,14,30):
            status, _, body = self.request(f"/analytics/?id={aliases[0]}&days={days}&p=2")
            self.assertEqual(200, status)
            for forbidden in ("fixture-person", "session-", "alarm-", "calendar-rotation", "elapsed_ms"):
                self.assertNotIn(forbidden, body)
            self.assertIn("알림 이력", body)
            self.assertIn("유효 클릭", body)
            for label_y in (162, 152):
                ticks = re.findall(rf'<text x="([\d.]+)" y="{label_y}" text-anchor="middle">(\d\d/\d\d)</text>', body)
                self.assertEqual(min(days, 8), len(ticks))
                self.assertEqual((a.clock_day(NOW)-a.timedelta(days=days-1)).strftime('%m/%d'), ticks[0][1])
                self.assertEqual(a.clock_day(NOW).strftime('%m/%d'), ticks[-1][1])
                positions = [float(x) for x, _ in ticks]
                self.assertTrue(all(right-left >= 40 for left, right in zip(positions, positions[1:])))
        self.assertEqual(self.digest, hashlib.sha256(self.file.read_bytes()).digest())

    def test_password_file_is_private_and_refuses_symlinks(self):
        file = Path(self.directory.name)/"pass"
        file.write_bytes(self.password)
        file.chmod(0o600)
        self.assertEqual(self.password, service.private_password(file))
        file.chmod(0o644)
        with self.assertRaises(ValueError):
            service.private_password(file)
        symlink = file.with_suffix(".link")
        os.symlink(file, symlink)
        with self.assertRaises(OSError):
            service.private_password(symlink)

    def test_missing_db_cannot_be_created(self):
        self.file.unlink()
        self.assertEqual(503, self.request("/analytics/")[0])
        self.assertFalse(self.file.exists())


if __name__ == "__main__":
    unittest.main()
