"""Read models for the private beta dashboard. No payloads or enrollment identifiers leave this module."""
import hashlib
import hmac
import re
from collections import Counter, defaultdict
from datetime import datetime, timedelta, timezone
from statistics import median

from server.analyze_measurements import notification_row, observed_recommendations
from server.rolling_report import GRACE_MS, VISITS, _observe, first_clean_visits, study_event_stream
from server.study import DAY

KST = timezone(timedelta(hours=9))
STUDY = "personalization-rolling-20261125"
DAY_COUNT = 14
KINDS = {
    "focus_recommendation_shown": "추천 표시", "focus_recommendation_selected": "추천 화면에서 선택",
    "focus_recommendation_started": "추천 화면에서 시작",
    "activity_selected": "미션 선택", "activity_started": "미션 시작",
    "activity_completed": "미션 완료", "activity_ended": "미션 종료",
}
ACTIVITY = re.compile(r"(?:course:(?:P[0-9]{2}|MBCT(?:2W|4W)?[0-9]{2})|free-mission:M[0-9]{2})")


def roster(db, key):
    rows = db.execute("""
        SELECT p.subject, a.arm, a.assigned_at FROM study_approvals p
        LEFT JOIN study_assignments a ON p.subject=a.subject AND p.study_id=a.study_id
        WHERE p.study_id=? AND NOT EXISTS(SELECT 1 FROM revoked r WHERE r.subject=p.subject)
        ORDER BY p.subject""", (STUDY,))
    return {hmac.new(key, ("dashboard:" + subject).encode(), hashlib.sha256).hexdigest()[:16]:
            (subject, arm, start) for subject, arm, start in rows}


def clock_day(ms):
    return datetime.fromtimestamp(ms / 1000, KST).date()


def short_activity(event):
    activity = event.get("activity_id", "")
    if not isinstance(activity, str) or not ACTIVITY.fullmatch(activity):
        return ""
    return activity.split(":")[1]


def participant(db, person, now, days):
    subject, arm, start = person
    first_day = clock_day(now) - timedelta(days=days - 1)
    from_ms = int(datetime.combine(first_day, datetime.min.time(), KST).timestamp() * 1000)
    events = study_event_stream(db, subject, STUDY, arm, now)
    days_out = {first_day + timedelta(days=i): Counter() for i in range(days)}
    totals, timeline, notifications, seen = Counter(), [], defaultdict(list), set()
    for at, collection, e, valid in events:
        if not valid:
            continue
        kind = e["kind"]
        if kind.startswith("notification_") and e.get("notification_id"):
            notifications[(collection, e["notification_id"])].append(e)
        if kind in VISITS:
            kind, label = "visits", "앱 방문"
            key = e["session_key"]
        elif kind in KINDS:
            label = KINDS[kind]
            key = e.get("decision_id") if kind.startswith("focus_recommendation_") else e.get("session_key")
            if not key:
                continue
        else:
            continue
        # Some versions emit the same foreground visit or mission lifecycle
        # stage twice. Assign it to the first occurrence before clipping.
        identity = (collection, kind, key)
        if identity in seen:
            continue
        seen.add(identity)
        if at < from_ms:
            continue
        totals[kind] += 1
        days_out[clock_day(at)][kind] += 1
        timeline.append((at, label, short_activity(e)))
    alarms = sorted((notification_row(group) for group in notifications.values()),
                    key=lambda row: row["anchor"], reverse=True)
    alarms = [row for row in alarms if row["anchor"] >= from_ms]
    delays = [row["delay"] for row in alarms if row["delay"] is not None]
    return dict(first_day=first_day, days=days_out, totals=totals, timeline=timeline[::-1],
                alarms=alarms, median_delay=median(delays) if delays else None)


def overview(db, people, now):
    counts = Counter(matched=len(people))
    arms = {name: Counter() for name in ("control", "personalized")}
    for subject, arm, start in people.values():
        stream = list(study_event_stream(db, subject, STUDY, arm, now))
        clean = [(collection, e) for _, collection, e, valid in stream if valid]
        counts["visited"] += any(at >= now - 90 * DAY for at in first_clean_visits(stream).values())
        counts["applied"] += any(e["telemetry"].get("version") == 3 and start is not None
                                 and start <= e["occurred_utc_ms"] < start + DAY_COUNT * DAY for _, e in clean)
        if start is None or start > now:
            continue
        counts["assigned"] += 1
        group = arms[arm]
        group["assigned"] += 1
        group.update(observed_recommendations(
            (collection, e) for collection, e in clean if e["telemetry"].get("version") == 3
            and start <= e["occurred_utc_ms"] < start + DAY_COUNT * DAY))
        end = start + DAY_COUNT * DAY
        if now < end + GRACE_MS:
            counts["tracking" if now < end else "grace"] += 1
            continue
        observed = _observe(db, subject, STUDY, arm, start, end, now, stream)
        group["mature"] += 1
        group["returned"] += observed["week2_observed_visit"]
        group["unknown"] += observed["week2_followup_unknown"]
        counts["mature"] += 1
        counts["returned"] += observed["week2_observed_visit"]
        counts["unknown"] += observed["week2_followup_unknown"]
    return counts, arms
