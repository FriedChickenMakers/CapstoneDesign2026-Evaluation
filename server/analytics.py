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


def roster(db, key, as_of=None):
    rows = db.execute("""
        SELECT p.subject, a.arm, a.assigned_at FROM study_approvals p
        LEFT JOIN study_assignments a ON p.subject=a.subject AND p.study_id=a.study_id
          AND (? IS NULL OR a.assigned_at<=?)
        WHERE p.study_id=? AND NOT EXISTS(SELECT 1 FROM revoked r WHERE r.subject=p.subject)
        ORDER BY p.subject""", (as_of, as_of, STUDY))
    return {hmac.new(key, ("dashboard:" + subject).encode(), hashlib.sha256).hexdigest()[:16]:
            (subject, arm, start) for subject, arm, start in rows}


def clock_day(ms):
    return datetime.fromtimestamp(ms / 1000, KST).date()


def short_activity(event):
    activity = event.get("activity_id", "")
    if not isinstance(activity, str) or not ACTIVITY.fullmatch(activity):
        return ""
    return activity.split(":")[1]


# Only participant-visible use counts. Enabling auto reminders or pressing the
# shorten button once does not establish that a later decision used that input.
HISTORY_POLICIES = {"focus-additional-history-v1", "focus-additional-history-preference-v2",
                    "focus-additional-history-preference-skip-v3"}
HISTORY_REASONS = {"saved-preference", "participation-history", "focus-method-preference",
                   "focus-frequency-more", "focus-frequency-less"}


def observed_group(db, person, now):
    subject, assigned, _ = person
    if assigned:
        return assigned, "무작위 배정"
    decisions, posts = defaultdict(list), defaultdict(list)
    shorter = {}
    reasons = set()
    for at, collection, event, valid in study_event_stream(db, subject, STUDY, None, now):
        if not valid:
            continue
        kind = event["kind"]
        if kind.startswith("focus_recommendation_") and event.get("decision_id"):
            decisions[collection, event["decision_id"]].append(event)
        elif kind == "notification_post_accepted" and event.get("notification_id"):
            posts[collection, event["notification_id"]].append(event)
        details = event.get("details") or {}
        if (kind in {"activity_selected", "activity_started"} and (event.get("activity_id") or "").startswith("course:MBCT")
                and details.get("entry_source") == "recommendation"):
            reasons.add("복습 추천 선택")
        if kind == "practice_step" and event.get("session_key") and details.get("step_index", -1) >= 0:
            key = collection, event.get("activity_id"), details.get("content_version"), details["step_index"]
            recommended = details.get("recommended_seconds", 0)
            actual = details.get("active_seconds", 0)
            prior = shorter.get(key)
            if prior and prior[0] < at and prior[1] != event["session_key"] and recommended == prior[2]:
                reasons.add("이전 단축 시간 재적용")
            if details.get("end_reason") == "too_long" and 0 < actual < recommended:
                shorter[key] = at, event["session_key"], actual
    for rows in decisions.values():
        snapshots = {(row.get("policy_id"), row.get("reason"), row.get("recommended_activity_id")) for row in rows}
        if len(snapshots) != 1:
            continue
        policy, reason, recommended = snapshots.pop()
        shown = sum(row["kind"] == "focus_recommendation_shown" for row in rows)
        chosen = any(row["kind"] in {"focus_recommendation_selected", "focus_recommendation_started"}
                     and recommended and row.get("activity_id") == recommended for row in rows)
        if (shown == 1 or (not shown and chosen)) and policy in HISTORY_POLICIES:
            if reason in HISTORY_REASONS or (reason or "").endswith("+basic-skip"):
                reasons.add("이력·선호 반영 추천")
    for rows in posts.values():
        if len(rows) == 1:
            event = rows[0]
            policy = event.get("policy_id")
            legacy_shift = (policy == "daily-adaptive-v2" and event.get("learned_samples", 0) > 0
                            and min(event["effective_minute"], event["preferred_minute"]) >= 0
                            and event["effective_minute"] != event["preferred_minute"])
            if policy == "daily-v3-auto-algorithm" or legacy_shift:
                reasons.add("학습 시각에 알림 게시")
    if reasons:
        return "personalized", "사용 기록 · " + ", ".join(sorted(reasons))
    return "control", "미배정 · 개인화 사용 근거 미관측"


def participant(db, person, now, days):
    subject, arm, start = person
    first_day = clock_day(now) - timedelta(days=days - 1)
    from_ms = int(datetime.combine(first_day, datetime.min.time(), KST).timestamp() * 1000)
    events = study_event_stream(db, subject, STUDY, arm, now)
    days_out = {first_day + timedelta(days=i): Counter() for i in range(days)}
    totals, timeline, notifications, seen = Counter(), [], defaultdict(list), set()
    observed_days, sessions, notification_visits = defaultdict(set), defaultdict(dict), {}
    for at, collection, e, valid in events:
        if not valid:
            continue
        kind = e["kind"]
        ctx = e.get("telemetry") or {}
        visit = ctx.get("visit_id")
        if visit and ctx.get("source_notification_id"):
            notification_visits.setdefault((collection, visit), at)
        if kind in ("activity_started", "activity_completed") and e.get("session_key"):
            sessions[collection, e["session_key"]].setdefault(kind, (at, e))
        if at >= from_ms and kind not in VISITS:
            if kind.startswith("notification_"):
                label = {"notification_due": "알림 예정", "notification_blocked": "알림 차단",
                         "notification_failed": "게시 실패", "notification_opened": "알림 클릭"}.get(kind, "알림 기록")
            elif kind.startswith("focus_recommendation_"):
                label = "추천"
            elif kind.startswith("activity_") or kind == "practice_step":
                label = "미션"
            else:
                label = "기타 기록"
            observed_days[clock_day(at)].add(label)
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
        if kind == "visits":
            observed_days[clock_day(at)].add("방문")
        timeline.append((at, label, short_activity(e)))
    alarms, first_reminders, ambiguous = [], {}, set()
    for group in notifications.values():
        row = notification_row(group)
        policies = {e.get("policy_id") or "" for e in group}
        post_policies = {e.get("policy_id") or "" for e in group if e["kind"] == "notification_post_accepted"}
        row["daily"] = all(p.startswith("daily-") for p in (post_policies or policies))
        if row["daily"] and row["posted"] is not None:
            day = clock_day(row["posted"])
            first_reminders[day] = min(first_reminders.get(day, row["posted"]), row["posted"])
        elif any(p.startswith("daily-") for p in policies):
            ambiguous.update(clock_day(e["occurred_utc_ms"]) for e in group
                             if e["kind"] in ("notification_post_accepted", "notification_post_recovered", "notification_opened"))
        if row["anchor"] >= from_ms:
            alarms.append(row)
    alarms.sort(key=lambda row: row["anchor"], reverse=True)
    direct = defaultdict(list)
    for (collection, _), stages in sessions.items():
        start, finish = stages.get("activity_started"), stages.get("activity_completed")
        if not start or not finish or finish[0] < max(from_ms, start[0]):
            continue
        if start[1].get("activity_id") != finish[1].get("activity_id") or not short_activity(finish[1]):
            continue
        if not all(_direct_stage(collection, stage, notification_visits) for stage in (start, finish)):
            continue
        at = finish[0]
        day = clock_day(at)
        first = first_reminders.get(day)
        if first is None or at < first:
            direct[day].append((at, short_activity(finish[1]), first is not None and day not in ambiguous))
    delays = [row["delay"] for row in alarms if row["delay"] is not None]
    return dict(first_day=first_day, days=days_out, totals=totals, timeline=timeline[::-1],
                alarms=alarms, median_delay=median(delays) if delays else None,
                observed_days=observed_days, direct=direct)


def _direct_stage(collection, stage, notification_visits):
    at, event = stage
    ctx = event.get("telemetry") or {}
    visit = ctx.get("visit_id")
    return bool(visit and ctx.get("source_notification_id") == ""
                and notification_visits.get((collection, visit), at + 1) > at)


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
