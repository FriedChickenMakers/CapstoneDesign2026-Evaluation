import copy
import sqlite3
import tempfile
from pathlib import Path
import unittest
import uuid

from server import study
from server.maintenance import maintain
from server.measurements import validate
from server.service import ApiError, EventService
from server.tests.test_extended_telemetry import activity, metadata
from server.tests.test_focus_measurements import focus
from server.tests.test_measurements import NOW, DAY


class StudyTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.path = Path(self.temp.name)/"db.sqlite"
        self.tokens = {str(i)*32:uuid.uuid4().hex for i in range(5)}
        self.start = NOW-13*DAY
        self.server = EventService(self.path,self.tokens,clock=lambda:NOW/1000)
        self.rows = [{"code":self.code(t)["participant_code"],"score":str(i//2)} for i,t in enumerate(self.tokens)]
        self.db = sqlite3.connect(self.path)
        self.addCleanup(self.db.close)

    def code(self, token):
        return self.server.handle("GET","/participant/code","Bearer "+token)

    def assign(self,rows=None):
        return study.assign(self.db, "pilot", self.start, self.start+14*DAY, rows or self.rows,
                            b"x"*32,self.start-1000)

    def test_cached_code_guards_allocation_inside_transaction(self):
        token, subject = next(iter(self.tokens.items()))
        cached = self.rows[0]["code"]
        def lookup(code):
            return self.server.handle("GET","/participant/code","Bearer "+token,expected_code=code)
        self.assertEqual(lookup(cached)["participant_code"],cached)
        with self.assertRaises(ApiError) as mismatch: lookup(self.rows[1]["code"])
        self.assertEqual((mismatch.exception.status,mismatch.exception.code),(409,"participant_code_conflict"))
        with self.assertRaises(ApiError) as malformed: lookup("")
        self.assertEqual(malformed.exception.status,400)
        self.db.execute("DELETE FROM participant_codes WHERE subject=?", (subject,))
        self.db.commit()
        with self.assertRaises(ApiError) as missing: lookup(cached)
        self.assertEqual(missing.exception.status,409)
        self.assertIsNone(self.db.execute("SELECT code FROM participant_codes WHERE subject=?",(subject,)).fetchone())

    def test_balanced_transaction_and_private_lease(self):
        with self.assertRaises(ValueError):
            self.assign(self.rows+[{"code":"0000","score":"2"}])
        self.assertEqual(self.db.execute("SELECT count(*) FROM studies").fetchone()[0],0)
        self.assign()
        with self.assertRaises(ValueError): self.assign()
        self.assertEqual(sorted(r[0] for r in self.db.execute("SELECT count(*) FROM study_assignments GROUP BY arm")),[2,3])
        self.assertEqual(list(self.db.execute("SELECT count(distinct arm) FROM study_assignments GROUP BY pair_number")),[(2,),(2,),(1,)])
        token = next(iter(self.tokens))
        self.assertNotIn("study",self.code(token))
        self.server.study_enabled=True
        grant = self.code(token)["study"]
        self.assertEqual(set(grant), {"id","arm","starts_utc_ms","ends_utc_ms"})
        self.server.clock=lambda: grant["ends_utc_ms"]/1000
        self.assertNotIn("study",self.code(token))
        maintain(self.path,Path(self.temp.name)/"backup",now=NOW/1000)
        self.server.handle("DELETE","/participant","Bearer "+token)
        maintain(self.path,Path(self.temp.name)/"backup",now=NOW/1000)
        with sqlite3.connect(next((Path(self.temp.name)/"backup").glob("*.sqlite"))) as snapshot:
            self.assertEqual(snapshot.execute("SELECT count(*) FROM study_assignments WHERE subject=?",(self.tokens[token],)).fetchone()[0],0)

    def test_tag_validation_replay_and_measured_itt(self):
        self.assign()
        subject, = self.db.execute("SELECT subject FROM study_assignments WHERE arm='control' LIMIT 1").fetchone()
        token = next(t for t,s in self.tokens.items() if s==subject)
        tag = dict(metadata(),version=3,study_id="pilot",study_arm="control")
        completion = dict(activity(),telemetry=tag,dataset="live")
        shown = dict(focus(at=NOW-1000),telemetry=tag,dataset="live",policy_id="focus-additional-calendar-v1",reason="calendar-rotation")
        self.assertTrue(validate(shown,NOW))
        late = dict(shown,event_id=uuid.uuid4().hex,decision_id=uuid.uuid4().hex,kind="focus_recommendation_completed",session_key=uuid.uuid4().hex,telemetry=metadata())
        self.assertTrue(validate(late,NOW))
        legacy_calendar = {k:v for k,v in late.items() if k != "telemetry"}
        self.assertTrue(validate(legacy_calendar,NOW))
        self.assertFalse(validate(dict(shown,telemetry=dict(tag,study_arm="personalized")),NOW))
        self.assertFalse(validate(dict(shown,policy_id="focus-additional-history-v1",reason="participation-history"),NOW))
        self.assertFalse(validate(dict(shown,reason="participation-history"),NOW))
        visit = dict(completion,kind="study_app_session_started",session_key=uuid.uuid4().hex,
                     event_id=uuid.uuid4().hex,activity_id="",elapsed_ms=1,boot_count=1)
        del visit["details"]
        self.assertTrue(validate(visit,NOW))
        self.assertFalse(validate(dict(visit,telemetry=metadata()),NOW))
        ordinary = dict(visit,event_id=uuid.uuid4().hex,kind="app_session_started",telemetry=metadata())
        debug = copy.deepcopy(completion)
        debug.update(event_id=uuid.uuid4().hex,session_key=uuid.uuid4().hex,telemetry=dict(tag,debug=True))
        mismatched = dict(visit,event_id=uuid.uuid4().hex,
                          telemetry=dict(tag,study_arm="personalized"),session_key=uuid.uuid4().hex)
        body = dict(schema_version=2,consent_version=2,collection_id=uuid.uuid4().hex,dropped_attempts=0,
                    expired_events=0,storage_error=False,events=[completion,shown,visit,ordinary,debug,mismatched,late,dict(legacy_calendar,event_id=uuid.uuid4().hex)])
        for _ in range(2):
            self.server.handle("POST","/measurements/batch","Bearer "+token,body)
        self.assertEqual(self.db.execute("SELECT count(*) FROM measurements").fetchone()[0],8)
        summary = study.report(self.db,"pilot",NOW+DAY)
        report = summary["arms"]["control"]
        self.assertAlmostEqual(summary["week2_observed_itt_difference_pp"], -100/report["assigned"])
        self.assertEqual(report["week2_active_observed"],1)
        self.assertEqual(report["week2_untagged_visit_subjects"],1)
        self.assertEqual(report["tagged_completed_sessions"],1)
        self.assertEqual(report["tagged_shown_decisions"],1)
        self.db.rollback()
        self.db.execute("DELETE FROM measurements WHERE event_id IN (?,?)",(visit["event_id"],ordinary["event_id"]))
        self.db.commit()
        self.assertEqual(study.report(self.db,"pilot",NOW+DAY)["arms"]["control"]["week2_active_observed"],0)
