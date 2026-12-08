"""Aggregate a rolling randomized study from a private, consistent database snapshot."""
import argparse
import json
import math
import sqlite3
import time
from collections import Counter, defaultdict
from contextlib import closing
from pathlib import Path

from server.analyze_measurements import notification_row, observed_recommendations
from server.study import ARMS, DAY

GRACE_MS = 2 * DAY
VISITS = {"app_session_started", "study_app_session_started"}


def _rate_summary(arms):
    if any(not arms[arm]["mature"] for arm in ARMS):
        return {"observed_difference_pp": None,
                "missingness_bounds_pp": None}
    points, bounds = {}, {}
    for arm, counts in arms.items():
        n, yes = counts["mature"], counts["week2_observed_visit"]
        points[arm] = yes/n
        bounds[arm] = (yes/n, (yes+counts["week2_followup_unknown"])/n)
    c, p = points["control"], points["personalized"]
    return {"observed_difference_pp": 100*(p-c),
            "missingness_bounds_pp": [100*(bounds["personalized"][0]-bounds["control"][1]),
                                      100*(bounds["personalized"][1]-bounds["control"][0])]}


def _paired_test(blocks, final, known):
    """Exact two-sided randomization test for the sharp null within intact blocks."""
    counts = Counter({"both_visit": 0, "only_control": 0, "only_personalized": 0, "neither_visits": 0})
    incomplete = 0
    for rows in blocks.values():
        if len(rows) != 2 or {arm for arm, _ in rows} != set(ARMS):
            incomplete += 1
            continue
        data = dict(rows)
        if data["control"] and data["personalized"]:
            counts["both_visit"] += 1
        elif data["control"] or data["personalized"]:
            counts["only_control" if data["control"] else "only_personalized"] += 1
        else:
            counts["neither_visits"] += 1
    p, interval = None, None
    if final and blocks and not incomplete and known:
        discordant = counts["only_control"] + counts["only_personalized"]
        tail = min(counts["only_control"], counts["only_personalized"])
        p = min(1., 2 * sum(math.comb(discordant,i) for i in range(tail+1)) / (2**discordant))
        # Within each independently randomized pair the observed contrast is one
        # of two values in [-1, 1], with expectation equal to its pair-average
        # causal effect. Invert Hoeffding's two-sided bound for the finite cohort.
        n = sum(counts.values())
        mean = (counts["only_personalized"] - counts["only_control"])/n
        radius = math.sqrt(2*math.log(40)/n)
        interval = [100*max(-1.,mean-radius), 100*min(1.,mean+radius)]
    return {"mature_complete_blocks_observed_outcomes": counts, "mature_incomplete_blocks": incomplete,
            "two_sided_exact_p": p, "conservative_95_paired_difference_pp": interval}


def _flow_keys(event):
    return {(field, event[field]) for field in ("session_key", "decision_id", "notification_id")
            if isinstance(event.get(field), str) and event[field]}


def study_event_stream(db, subject, study_id, arm, now):
    """Classify retained events as of the same receipt snapshot before clipping a chart."""
    rows = []
    dirty = set()
    for occurred, collection, raw in db.execute("""
            SELECT m.occurred,m.collection_id,m.payload FROM measurements m
            JOIN measurement_receipts r ON m.subject=r.subject AND m.event_id=r.event_id
            WHERE m.subject=? AND m.occurred<=? AND r.received<=?
            ORDER BY m.occurred,m.event_id""", (subject, now, now)):
        event = json.loads(raw)
        if event["dataset"] != "live":
            continue
        context = event.get("telemetry") or {}
        valid = (context.get("version") in (2, 3)
                 and context.get("classified") is True and context.get("qa") is False
                 and context.get("debug") is False and
                 (context.get("version") != 3 or
                  (context.get("study_id"), context.get("study_arm")) == (study_id, arm)))
        keys = {(collection, field, value) for field, value in _flow_keys(event)}
        if not valid:
            dirty.update(keys)
        rows.append((occurred, collection, event, valid, keys))
    for occurred, collection, event, valid, keys in rows:
        yield occurred, collection, event, valid and dirty.isdisjoint(keys)


def first_clean_visits(stream):
    """The ordinary and study-tagged entry share a session within a collection."""
    visits = {}
    for at, collection, event, valid in stream:
        if valid and event["kind"] in VISITS:
            visits.setdefault((collection, event["session_key"]), at)
    return visits


def _observe(db, subject, study_id, arm, start, end, now, stream=None):
    if stream is None:
        stream = list(study_event_stream(db, subject, study_id, arm, now))
    clean_streams, first_visits = set(), first_clean_visits(stream)
    excluded_live = False
    tagged_events = tagged_visit = ordinary_visit = week2 = False
    completed, recommendation_events = set(), []
    notifications, blocked = defaultdict(list), set()
    for occurred, collection, e, valid in stream:
        in_window = start <= occurred < end
        if not valid:
            excluded_live |= in_window
            continue
        kind = e["kind"]
        if kind.startswith("notification_") and e.get("notification_id") and occurred < end + GRACE_MS:
            # The cohort is determined by the accepted post, not the date of a
            # later click. Include surrounding events to diagnose duplicate posts.
            notifications[collection, e["notification_id"]].append(e)
            if (in_window and kind == "notification_blocked" and e.get("policy_id", "").startswith("daily-")
                    and e.get("reason") in ("permission_required", "permission_denied")):
                blocked.add((collection, e["notification_id"]))
        if not in_window:
            continue
        clean_streams.add(collection)
        tagged = e["telemetry"].get("version") == 3
        tagged_events |= tagged
        if kind in VISITS and first_visits[(collection, e["session_key"])] >= start + 7*DAY:
            week2 = True
            tagged_visit |= tagged
            ordinary_visit |= not tagged
        if tagged and kind == "activity_completed" and e.get("session_key"):
            completed.add((collection, e["session_key"]))
        if tagged and kind.startswith("focus_recommendation_"):
            recommendation_events.append((collection, e))

    funnel = observed_recommendations(recommendation_events)
    daily_posts, daily_opens = 0, 0
    for events in notifications.values():
        if not any(e["kind"] == "notification_post_accepted" and e.get("policy_id", "").startswith("daily-")
                   for e in events):
            continue
        row = notification_row(events)
        if row["posted"] is not None and start <= row["posted"] < end:
            daily_posts += 1
            daily_opens += row["delay"] is not None
    # Without a post-assignment release observation and a full clean transmission
    # watermark we cannot infer a nonvisit from an empty week.
    quality = {collection: (not dropped and not expired and not error and updated <= now and through >= end)
               for collection,dropped,expired,error,updated,through in db.execute("""
                SELECT collection_id,dropped,expired,storage_error,updated,complete_through
                FROM measurement_quality WHERE subject=?""", (subject,))}
    covered = bool(clean_streams) and not excluded_live and all(quality.get(c, False) for c in clean_streams)
    return dict(tagged_any=tagged_events, week2_observed_visit=week2,
                week2_tagged_visit=tagged_visit, week2_untagged_visit=ordinary_visit,
                week2_followup_unknown=not week2 and not covered, week2_covered_no_visit=not week2 and covered,
                collection_coverage_confirmed=covered, tagged_completed_sessions=len(completed),
                tagged_completers=bool(completed), tagged_shown_decisions=funnel["shown"],
                tagged_starts_after_matched_show=funnel["matched_start"], daily_permission_blocked_subjects=bool(blocked),
                daily_posts=daily_posts, daily_opens_after_post=daily_opens)


def report(db, study_id, now):
    """Report available data as of a consistent snapshot; emit counts only."""
    if not db.in_transaction:
        db.execute("BEGIN")
    plan = db.execute("""SELECT s.starts, r.enrollment_ends, r.duration_ms, r.next_position
        FROM rolling_studies r JOIN studies s ON s.id=r.study_id WHERE r.study_id=?""", (study_id,)).fetchone()
    if not plan:
        raise ValueError("Unknown rolling study")
    starts, closes, duration, allocated = plan
    if duration != 14*DAY:
        raise ValueError("Report requires prespecified 14-day follow-up")
    keys = ("assigned", "pending_window", "pending_upload_grace", "mature", "tagged_any_to_date",
            "tagged_focus_shown_subjects_to_date", "tagged_any", "week2_observed_visit", "week2_tagged_visit", "week2_untagged_visit",
            "week2_followup_unknown", "week2_covered_no_visit", "collection_coverage_confirmed",
            "tagged_completed_sessions", "tagged_completers", "tagged_shown_decisions",
            "tagged_starts_after_matched_show", "daily_permission_blocked_subjects", "daily_posts",
            "daily_opens_after_post")
    arms = {arm: Counter(dict.fromkeys(keys, 0)) for arm in ARMS}
    blocks = defaultdict(list)
    for subject, arm, assigned, block in db.execute("""
            SELECT subject,arm,assigned_at,pair_number FROM study_assignments WHERE study_id=? AND assigned_at<=?
            AND subject NOT IN (SELECT subject FROM revoked)""", (study_id, now)):
        c = arms[arm]
        c["assigned"] += 1
        end = assigned + duration
        observations = _observe(db, subject, study_id, arm, assigned, end, now)
        c["tagged_any_to_date"] += observations["tagged_any"]
        c["tagged_focus_shown_subjects_to_date"] += observations["tagged_shown_decisions"] > 0
        if now < end:
            c["pending_window"] += 1
        elif now < end+GRACE_MS:
            c["pending_upload_grace"] += 1
        else:
            c["mature"] += 1
            c.update(observations)
            blocks[block].append((arm, observations["week2_observed_visit"]))
    for c in arms.values():
        n = c["mature"]
        c["observed_itt_rate"] = c["week2_observed_visit"]/n if n else None
        c["completed_sessions_per_assigned_mature"] = c["tagged_completed_sessions"]/n if n else None
    final = now >= closes+duration+GRACE_MS
    retained = sum(c["assigned"] for c in arms.values())
    # The durable allocation counter also detects withdrawal of an entire pair.
    # A report at an earlier as-of time can differ from a later snapshot's count.
    known = retained == allocated and all(c["week2_followup_unknown"] == 0 for c in arms.values())
    return dict(study=study_id, analysis="rolling-participant-v1", as_of_utc_ms=now,
                enrollment_starts_utc_ms=starts, enrollment_ends_utc_ms=closes,
                lifetime_assignments_in_snapshot=allocated, retained_assignments_as_of=retained,
                duration_days=14, upload_grace_days=2, earliest_final_snapshot_utc_ms=closes+duration+GRACE_MS,
                final_cutoff_reached=final, arms=arms, **_rate_summary(arms),
                block_randomization=_paired_test(blocks, final, known),
                interpretation="Release/live, classified, non-QA, non-debug. Each installation is anchored to its own assignment. "
                "Mature outcomes use [assignment, +14 days) and at least 48 hours for upload; week two starts at day 7. "
                "Observed visit includes tagged and ordinary app visits; the coverage groups may overlap. "
                "A tagged event confirms client study metadata. A missing tag cannot establish exposure. "
                "Completion and matched recommendation counts require matching tags; display-to-start does not require a selection. "
                "Daily notifications are anchored to a confirmed post in follow-up; verified clicks are observed before the end of its upload grace. "
                "Notification counts are descriptive; "
                "no permission-block event cannot establish permission. Revoked assignments are removed. "
                "The exact blocked randomization test requires final follow-up, complete pairs, all original assignments retained and known outcomes. The conservative 95% paired interval uses a two-sided Hoeffding bound over independent blocks. Missingness bounds "
                "allow all unknown outcomes to vary. Interim estimates are exploratory; freeze one private final snapshot.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("database", type=Path)
    parser.add_argument("study_id")
    parser.add_argument("--as-of-ms", type=int, help="Use a consistent, timestamped analysis snapshot.")
    args = parser.parse_args()
    with closing(sqlite3.connect(args.database.resolve().as_uri()+"?mode=ro", uri=True)) as db:
        result = report(db, args.study_id, args.as_of_ms if args.as_of_ms is not None else int(time.time()*1000))
    print(json.dumps(result, indent=2, sort_keys=True))


if __name__ == "__main__":
    main()
