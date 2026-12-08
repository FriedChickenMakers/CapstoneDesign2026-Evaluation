import json
import sqlite3
import unittest

from server.rolling_report import DAY, report


class RollingReportTests(unittest.TestCase):
    def setUp(self):
        self.db = sqlite3.connect(":memory:")
        self.addCleanup(self.db.close)
        self.db.executescript("""
            CREATE TABLE studies(id TEXT, starts INT, ends INT);
            CREATE TABLE rolling_studies(study_id TEXT, enrollment_ends INT, duration_ms INT, next_position INT);
            CREATE TABLE study_assignments(study_id TEXT, subject TEXT, arm TEXT, assigned_at INT,pair_number INT);
            CREATE TABLE revoked(subject TEXT);
            CREATE TABLE measurements(subject TEXT, event_id TEXT, collection_id TEXT, occurred INT, payload TEXT);
            CREATE TABLE measurement_receipts(subject TEXT, event_id TEXT, received INT);
            CREATE TABLE measurement_quality(subject TEXT, collection_id TEXT, dropped INT, expired INT,
                storage_error INT, updated INT, complete_through INT);
        """)
        self.db.execute("INSERT INTO studies VALUES('study',0,?)", (50*DAY,))
        self.db.execute("INSERT INTO rolling_studies VALUES('study',?,?,0)", (36*DAY,14*DAY))
        self.serial = 0

    def assign(self, subject, arm, at, block=1):
        self.db.execute("UPDATE rolling_studies SET next_position=next_position+1")
        self.db.execute("INSERT INTO study_assignments VALUES('study',?,?,?,?)", (subject, arm, at, block))

    def event(self, subject, arm, day, kind="app_session_started", received=None, tagged=True,
              dataset="live", qa=False, collection="stream", **extra):
        self.serial += 1
        ctx = dict(version=2, classified=True, debug=False, qa=qa)
        if tagged:
            ctx.update(version=3, study_id="study", study_arm=arm)
        at = round(day * DAY)
        e = dict(kind=kind, telemetry=ctx, session_key="session-"+str(self.serial), dataset=dataset,
                 occurred_utc_ms=at)
        if kind.startswith("notification_"):
            e.update(elapsed_ms=at, boot_count=1, scheduled_utc_ms=DAY, preferred_minute=500,
                     effective_minute=520, learned_samples=1)
        e.update(extra)
        self.db.execute("INSERT INTO measurements VALUES(?,?,?,?,?)", (subject,self.serial,collection,at,json.dumps(e)))
        self.db.execute("INSERT INTO measurement_receipts VALUES(?,?,?)", (subject,self.serial,(day if received is None else received)*DAY))

    def clean(self, subject, day, dropped=0):
        self.db.execute("INSERT INTO measurement_quality VALUES(?,?,?,0,0,?,?)",
                        (subject,"stream",dropped,day*DAY,day*DAY))

    def test_staggered_eligibility_individual_horizon_and_grace(self):
        self.assign("early","control",DAY)
        self.assign("late","personalized",9*DAY)
        self.assign("grace","control",4*DAY)
        self.assign("erased","personalized",DAY)
        self.db.execute("INSERT INTO revoked VALUES('erased')")
        self.event("early","control",8,tagged=False)
        self.event("early","control",8,kind="study_app_session_started")
        self.event("late","personalized",8)
        self.event("late","personalized",16)
        mid = report(self.db,"study",19*DAY)
        self.assertEqual(mid["arms"]["control"]["pending_upload_grace"],1)
        self.assertEqual(mid["arms"]["control"]["week2_observed_visit"],1)
        self.assertEqual(mid["arms"]["personalized"]["pending_window"],1)
        self.assertEqual(mid["arms"]["personalized"]["assigned"],1)
        self.assertIsNone(mid["observed_difference_pp"])
        self.assertIsNone(mid["arms"]["personalized"]["observed_itt_rate"])
        later = report(self.db,"study",25*DAY)
        self.assertEqual(later["arms"]["personalized"]["week2_observed_visit"],1)
        self.assertEqual(later["arms"]["control"]["week2_followup_unknown"],1)
        self.assertEqual(later["missingness_bounds_pp"], [0.,50.])
        self.assertIsNone(later["block_randomization"]["two_sided_exact_p"])

    def test_final_block_randomization(self):
        for i in range(4):
            a, b = str(i)+"a", str(i)+"b"
            self.assign(a,"control",DAY,i+1)
            self.assign(b,"personalized",DAY,i+1)
            self.event(a,"control",2)
            self.clean(a,18)
            self.event(b,"personalized",8)
        result = report(self.db,"study",60*DAY)
        self.assertEqual(result["observed_difference_pp"],100.)
        self.assertEqual(result["block_randomization"]["two_sided_exact_p"],2/16)
        low, high = result["block_randomization"]["conservative_95_paired_difference_pp"]
        self.assertLess(low, 0)
        self.assertEqual(high, 100.)
        self.assertEqual(result["block_randomization"]["mature_complete_blocks_observed_outcomes"]["only_personalized"],4)
        self.assign("extra","control",DAY,5)
        self.assertIsNone(report(self.db,"study",60*DAY)["block_randomization"]["two_sided_exact_p"])

    def test_coverage_and_dirty_flow_exclusion(self):
        for subject in ("clean","dropped","qatouch","wrong","synthetic","late"):
            self.assign(subject,"control",DAY)
            self.event(subject,"control",2)
        self.clean("clean",18)
        self.clean("dropped",18,dropped=1)
        self.clean("qatouch",18)
        self.event("qatouch","control",8,session_key="mixed")
        self.event("qatouch","control",8,session_key="mixed",qa=True)
        self.event("wrong","personalized",9)
        self.event("synthetic","control",9,dataset="synthetic")
        self.event("late","control",9,received=20)
        self.event("clean","control",15)  # exclusive end
        c = report(self.db,"study",19*DAY)["arms"]["control"]
        self.assertEqual(c["week2_covered_no_visit"],1)
        self.assertEqual(c["week2_followup_unknown"],5)
        self.assertEqual(c["week2_observed_visit"],0)
        self.assertEqual(c["observed_itt_rate"],0)

    def test_recommendations_notifications_and_completions(self):
        self.assign("x","personalized",0)
        def add(day, kind, **kw):
            return self.event("x","personalized",day,kind,**kw)
        match = {"decision_id":"d","recommended_activity_id":"walk","policy_id":"history",
                 "activity_id":"walk", "reason":"participation-history"}
        add(1,"focus_recommendation_started",**match)
        add(3,"focus_recommendation_shown",**match)
        add(4,"focus_recommendation_started",**dict(match, recommended_activity_id="read"))
        self.assertEqual(report(self.db,"study",17*DAY)["arms"]["personalized"]["tagged_starts_after_matched_show"],0)
        add(5,"focus_recommendation_started",**match)
        add(6,"activity_completed",session_key="once")
        add(7,"activity_completed",session_key="once")
        add(8,"activity_completed",session_key="no",tagged=False)
        notif = {"notification_id":"n","policy_id":"daily-v3-auto","reason":"none","tagged":False}
        add(8,"notification_post_accepted",**notif)
        add(9,"notification_opened",**notif)
        add(10,"notification_blocked",**dict(notif, reason="permission_denied", notification_id="other"))
        c = report(self.db,"study",17*DAY)["arms"]["personalized"]
        self.assertEqual(c["tagged_shown_decisions"],1)
        self.assertEqual(c["tagged_starts_after_matched_show"],1)
        self.assertEqual(c["tagged_completed_sessions"],1)
        self.assertEqual(c["tagged_completers"],1)
        self.assertEqual(c["daily_posts"],1)
        self.assertEqual(c["daily_opens_after_post"],1)
        self.assertEqual(c["daily_permission_blocked_subjects"],1)

    def test_visit_boundary_is_first_foreground_entry_and_entire_flow_is_classified(self):
        for subject in ("echo", "mixed", "genuine"):
            self.assign(subject, "control", 0)
            self.clean(subject, 18)
        self.event("echo", "control", 6.99999, tagged=False, session_key="one")
        self.event("echo", "control", 7.00001, kind="study_app_session_started", session_key="one")
        self.event("mixed", "control", 13, session_key="two")
        self.event("mixed", "control", 14.00001, qa=True, session_key="two")
        self.event("genuine", "control", 7, tagged=False, session_key="three")
        self.event("genuine", "control", 7.01, kind="study_app_session_started", session_key="three")
        counts = report(self.db, "study", 18*DAY)["arms"]["control"]
        self.assertEqual(counts["week2_observed_visit"], 1)
        self.assertEqual(counts["week2_followup_unknown"], 1)
        self.assertEqual(counts["week2_covered_no_visit"], 1)

    def test_same_ids_in_different_collections_do_not_match_or_collapse(self):
        self.assign("x", "control", 0)
        def add(collection, at, kind, **details):
            self.event("x", "control", at, kind, collection=collection, **details)
        alarm = dict(notification_id="same", policy_id="daily-fixture")
        add("first", 2, "notification_post_accepted", **alarm)
        add("second", 3, "notification_opened", **alarm)
        focus = dict(decision_id="decision", recommended_activity_id="walk", policy_id="one",
                     activity_id="walk", reason="rotation")
        add("first", 2, "focus_recommendation_shown", **focus)
        add("second", 3, "focus_recommendation_started", **focus)
        for collection in ("first", "second"):
            add(collection, 4, "activity_completed", session_key="same-session")
        group = report(self.db, "study", 18*DAY)["arms"]["control"]
        self.assertEqual((1, 0), (group["daily_posts"], group["daily_opens_after_post"]))
        self.assertEqual((1, 0), (group["tagged_shown_decisions"], group["tagged_starts_after_matched_show"]))
        self.assertEqual(2, group["tagged_completed_sessions"])

    def test_rolling_alarms_follow_posts_through_fixed_grace(self):
        self.assign("x", "control", DAY)
        def alarm(name, at, kind, **extra):
            self.event("x", "control", at, kind, notification_id=name, policy_id="daily-test", **extra)
        post, click = "notification_post_accepted", "notification_opened"
        alarm("pre", .999, post)
        alarm("pre", 1.1, click)
        alarm("straddles", 14.999, post)
        alarm("straddles", 15.001, click)
        alarm("reboot", 13, post)
        alarm("reboot", 13.1, click, boot_count=2)
        alarm("duplicate", 11, post)
        alarm("duplicate", 11.1, post)
        alarm("duplicate", 11.2, click)
        alarm("late", 14, post)
        alarm("late", 17.01, click)
        alarm("outside", 15, post)
        group = report(self.db, "study", 22*DAY)["arms"]["control"]
        self.assertEqual((3, 1), (group["daily_posts"], group["daily_opens_after_post"]))

    def test_secondary_recommendation_requires_consistent_selected_session_if_observed(self):
        self.assign("x", "control", 0)
        def focus(key, kind, at, session):
            self.event("x", "control", at, "focus_recommendation_"+kind, decision_id=key,
                       activity_id="walk", recommended_activity_id="walk", policy_id="p", reason="history",
                       session_key=session)
        for key in ("missing-selection", "different-session", "matched"):
            focus(key, "shown", 2, "")
        focus("missing-selection", "started", 4, "direct")
        focus("different-session", "selected", 2.2, "one")
        focus("different-session", "started", 2.3, "two")
        focus("matched", "selected", 2.2, "m")
        focus("matched", "started", 2.3, "m")
        group = report(self.db, "study", 19*DAY)["arms"]["control"]
        self.assertEqual((3, 2), (group["tagged_shown_decisions"], group["tagged_starts_after_matched_show"]))
