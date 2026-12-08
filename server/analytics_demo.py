"""Isolated presentation fixture. This module only ever opens a new in-memory DB."""
import hashlib
import json
import sqlite3
from datetime import datetime

from server.analytics import KST, STUDY
from server.study import DAY, initialize

AS_OF = int(datetime(2026, 12, 7, 18, 0, tzinfo=KST).timestamp()*1000)


def sample_database():
    db = sqlite3.connect(":memory:")
    initialize(db)
    db.executescript("""
        CREATE TABLE revoked(subject TEXT PRIMARY KEY);
        CREATE TABLE measurements(subject TEXT,event_id TEXT,collection_id TEXT,occurred INTEGER,payload TEXT);
        CREATE TABLE measurement_receipts(subject TEXT,event_id TEXT,received INTEGER);
        CREATE TABLE measurement_quality(subject TEXT,collection_id TEXT,dropped INTEGER,expired INTEGER,
            storage_error INTEGER,updated INTEGER,complete_through INTEGER);
    """)
    for i in range(4):
        subject = "fixture-person-" + str(i)
        arm = ("control", "personalized")[i % 2]
        start = AS_OF - (19 - 4 * i) * DAY
        db.execute("INSERT INTO study_approvals VALUES(?,?)", (STUDY, subject))
        db.execute("""INSERT INTO study_assignments(study_id,subject,pair_number,arm,assigned_at)
                      VALUES(?,?,?,?,?)""", (STUDY, subject, i // 2, arm, start))
        for d in range(0, 17 - 4 * i):
            if (d+i) % 4 == 2:
                continue
            minute_shift = (15 if d == 0 else (d * 53 + i * 7) % 165 - 80)
            at = start + d * DAY + minute_shift * 60000
            session = f"session-{d}"
            alarm = f"alarm-{d}"
            mission = f"free-mission:M0{(i+d)%7+1}"
            delay = (2 + (d * 7 + i * 3) % 19) * 60000
            kinds = [("notification_due", -delay-90000), ("notification_post_accepted", -delay-60000)]
            if d % 3:
                kinds.append(("notification_opened", -60000))
            kinds.extend([("study_app_session_started", 0), ("focus_recommendation_shown", 12000)])
            if (d + i) % 6 != 3:
                kinds.extend([("focus_recommendation_selected", 16000),
                              ("focus_recommendation_started", 20000)])
            kinds.append(("activity_started", 20000))
            if d % 5:
                kinds.append(("activity_completed", 140000))
            for kind, offset in kinds:
                is_alarm = kind.startswith("notification_")
                when = at + offset
                event_id = hashlib.sha256(f"{subject}-{d}-{kind}".encode()).hexdigest()[:32]
                data = dict(kind=kind, occurred_utc_ms=when, dataset="live", notification_id=alarm if is_alarm else "",
                            scheduled_utc_ms=at-delay-90000 if is_alarm else 0,
                            policy_id="daily-sample" if is_alarm else "none", reason="none",
                            elapsed_ms=3600000+offset, boot_count=1, activity_id="" if is_alarm or kind in ("study_app_session_started",) else mission,
                            session_key="" if is_alarm else session, preferred_minute=1060, effective_minute=1060,
                            learned_samples=2, telemetry=dict(classified=True, qa=False, debug=False, version=3,
                                                             study_id=STUDY, study_arm=arm))
                if kind.startswith("focus_"):
                    data.update(decision_id="choice-"+str(d), recommended_activity_id=mission,
                                policy_id="focus-additional-calendar-v1" if arm == "control" else "focus-additional-history-v1",
                                reason="calendar-rotation" if arm == "control" else "participation-history")
                db.execute("INSERT INTO measurements VALUES(?,?,?,?,?)", (subject, event_id, "fixture", when, json.dumps(data)))
                db.execute("INSERT INTO measurement_receipts VALUES(?,?,?)", (subject, event_id, when+100))
        db.execute("INSERT INTO measurement_quality VALUES(?,?,0,0,0,?,?)", (subject, "fixture", AS_OF, AS_OF))
    db.commit()
    db.execute("PRAGMA query_only=ON")
    return db
