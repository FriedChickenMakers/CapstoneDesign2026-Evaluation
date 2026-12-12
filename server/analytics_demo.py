"""Isolated presentation fixture. This module only ever opens a new in-memory DB."""
import hashlib
import json
import sqlite3
from datetime import datetime, time, timedelta

from server.analytics import KST, STUDY
from server.study import DAY, initialize

AS_OF = int(datetime(2026, 12, 9, 18, 0, tzinfo=KST).timestamp()*1000)


def evening_notification_example():
    """Isolated DEMO-01 replay. It has no enrollment, subject or database rows."""
    # (scheduled, posted, clicked), on the local clock. Post lag and evening clicks
    # are synthetic inputs. Scheduled values are the Android ActivityReminderPolicy
    # replay, starting at 15:00, updating only after a tap. A missing day has
    # no observed post. A missing click retains the post but adds no observation.
    trace = (
        None, None, None,  # Nov 21 visit only, Nov 22–23 no observations.
        ("15:00", "15:03:12", "19:36:36"),
        ("15:00", "15:02:31", "20:14:13"),
        None,
        ("15:00", "15:04:27", None),
        ("15:00", "15:01:31", "19:48:07"),
        ("17:00", "17:05:09", "20:37:45"),
        ("19:00", "19:02:42", "19:26:12"),
        None,
        ("19:29", "19:32:18", "02:17:42"),  # Dec 2 post, opened the next morning.
        ("19:29", "19:30:08", "19:53:26"),
        ("19:29", "19:33:03", None),
        ("19:29", "19:31:44", "20:08:08"),
        None,
        ("19:33", "19:36:18", "19:47:06"),
        ("19:33", "19:37:22", "20:21:10"),
    )
    start = datetime(2026, 11, 21, tzinfo=KST)
    groups = {}
    for day, times in enumerate(trace):
        midnight = start + timedelta(days=day)
        alarms = []
        groups[midnight.date()] = dict(alarms=alarms, direct=[], labels={"방문"} if day == 0 else set())
        if times is None:
            continue
        scheduled, posted, clicked = [
            datetime.combine(midnight.date(), time.fromisoformat(clock), KST) if clock else None
            for clock in times
        ]
        if clicked and clicked < posted:
            clicked += timedelta(days=1)
        row = dict(scheduled=int(scheduled.timestamp() * 1000), posted=int(posted.timestamp() * 1000),
                   delay=int((clicked - posted).total_seconds() * 1000) if clicked else None,
                   status="합성 클릭" if clicked else "클릭 미관측")
        alarms.append((posted, clicked, row))
    return groups


def sample_database(include_unassigned=False):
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
            # Two presentation scenarios: a practice before a later daily post,
            # and a practice on a day without an observed daily post.
            alarm_shift = delay + 30 * 60000 if include_unassigned and d % 5 == 1 else 0
            no_post = include_unassigned and d % 5 == 2
            visit_source = alarm if d % 3 and not alarm_shift and not no_post else ""
            for kind, offset in kinds:
                is_alarm = kind.startswith("notification_")
                if is_alarm and no_post:
                    continue
                if is_alarm:
                    offset += alarm_shift
                when = at + offset
                event_id = hashlib.sha256(f"{subject}-{d}-{kind}".encode()).hexdigest()[:32]
                data = dict(kind=kind, occurred_utc_ms=when, dataset="live", notification_id=alarm if is_alarm else "",
                            scheduled_utc_ms=at-delay-90000+alarm_shift if is_alarm else 0,
                            policy_id="daily-sample" if is_alarm else "none", reason="none",
                            elapsed_ms=3600000+offset, boot_count=1, activity_id="" if is_alarm or kind in ("study_app_session_started",) else mission,
                            session_key="" if is_alarm else session, preferred_minute=1060, effective_minute=1060,
                            learned_samples=2, telemetry=dict(classified=True, qa=False, debug=False, version=3,
                                                             study_id=STUDY, study_arm=arm,
                                                             visit_id="" if is_alarm else session,
                                                             source_notification_id="" if is_alarm else visit_source))
                if kind.startswith("focus_"):
                    data.update(decision_id="choice-"+str(d), recommended_activity_id=mission,
                                policy_id="focus-additional-calendar-v1" if arm == "control" else "focus-additional-history-v1",
                                reason="calendar-rotation" if arm == "control" else "participation-history")
                db.execute("INSERT INTO measurements VALUES(?,?,?,?,?)", (subject, event_id, "fixture", when, json.dumps(data)))
                db.execute("INSERT INTO measurement_receipts VALUES(?,?,?)", (subject, event_id, when+100))
        db.execute("INSERT INTO measurement_quality VALUES(?,?,0,0,0,?,?)", (subject, "fixture", AS_OF, AS_OF))
    if include_unassigned:
        for reason in ("saved-preference", "catalog-default-no-history"):
            subject = "fixture-unassigned-" + reason
            db.execute("INSERT INTO study_approvals VALUES(?,?)", (STUDY, subject))
            at = AS_OF - DAY
            event = dict(kind="focus_recommendation_shown", occurred_utc_ms=at, dataset="live",
                         decision_id="fixture-choice", recommended_activity_id="free-mission:M17", activity_id="free-mission:M17",
                         policy_id="focus-additional-history-preference-skip-v3", reason=reason,
                         telemetry=dict(version=2, classified=True, qa=False, debug=False))
            db.execute("INSERT INTO measurements VALUES(?,?,?,?,?)", (subject, "fixture-show", "fixture", at, json.dumps(event)))
            db.execute("INSERT INTO measurement_receipts VALUES(?,?,?)", (subject, "fixture-show", at))
    db.commit()
    db.execute("PRAGMA query_only=ON")
    return db
