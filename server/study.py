"""Private randomized studies with frozen survey cohorts or rolling recruitment."""
import argparse
import csv
import hashlib
import hmac
import json
from pathlib import Path
import re
import secrets
import sqlite3
import time

from server.participant_codes import ALPHABET

DAY = 86400000
ID = re.compile(r"[A-Za-z0-9._-]{1,48}")
ARMS = ("control", "personalized")
ROLLING_DAYS = 14
POPULATIONS = ("eligible-installs", "approved-codes")
SURVEY_DEBUG_HISTORY_AMENDMENT = "personalization-rolling-20261125"


def initialize(db):
    db.execute("""CREATE TABLE IF NOT EXISTS studies (
        id TEXT PRIMARY KEY, starts INTEGER NOT NULL, ends INTEGER NOT NULL)""")
    db.execute("""CREATE TABLE IF NOT EXISTS study_assignments (
        study_id TEXT NOT NULL, subject TEXT NOT NULL, pair_number INTEGER NOT NULL,
        arm TEXT NOT NULL CHECK(arm IN ('control','personalized')), PRIMARY KEY(study_id,subject))""")
    if "assigned_at" not in {r[1] for r in db.execute("PRAGMA table_info(study_assignments)")}:
        db.execute("ALTER TABLE study_assignments ADD COLUMN assigned_at INTEGER")
    db.execute("""CREATE TABLE IF NOT EXISTS rolling_studies (
        study_id TEXT PRIMARY KEY, enrollment_ends INTEGER NOT NULL, duration_ms INTEGER NOT NULL,
        population TEXT NOT NULL, versions TEXT NOT NULL, seed BLOB NOT NULL,
        next_position INTEGER NOT NULL DEFAULT 0)""")
    db.execute("""CREATE TABLE IF NOT EXISTS study_approvals (
        study_id TEXT NOT NULL, subject TEXT NOT NULL, PRIMARY KEY(study_id,subject))""")


def configure_rolling(db, study_id, starts, builds, population, now):
    """Freeze the protocol and secret randomization seed before recruitment."""
    if (not ID.fullmatch(study_id) or type(starts) is not int or starts < now
            or population not in POPULATIONS or not builds
            or not all(len(pair) == 2 and ID.fullmatch(pair[0]) and
                       re.fullmatch(r"[A-Za-z0-9._-]{1,80}", pair[1])
                       and pair[1] != "unknown" for pair in builds)):
        raise ValueError("Expected a prospective start, study ID, population and verified version/build pairs")
    versions = json.dumps(sorted(set(tuple(pair) for pair in builds)))
    duration = ROLLING_DAYS * DAY
    close = starts + duration
    with db:
        db.execute("BEGIN IMMEDIATE")
        if db.execute("SELECT 1 FROM studies WHERE id=? OR (starts<? AND ends>?)",
                      (study_id, close + duration, starts)).fetchone():
            raise ValueError("Study already exists or overlaps recruitment/follow-up")
        db.execute("INSERT INTO studies VALUES(?,?,?)", (study_id, starts, close + duration))
        db.execute("""INSERT INTO rolling_studies(study_id,enrollment_ends,duration_ms,population,versions,seed)
                    VALUES(?,?,?,?,?,?)""",
                   (study_id, close, duration, population, versions, secrets.token_bytes(32)))
    return {"study": study_id, "starts_utc_ms": starts, "enrollment_ends_utc_ms": close,
            "last_followup_ends_utc_ms": close + duration, "population": population}


def approve_codes(db, study_id, codes, now):
    """Authorize consent-verified participants for later randomization at lookup."""
    with db:
        db.execute("BEGIN IMMEDIATE")
        if not db.execute("""SELECT 1 FROM rolling_studies WHERE study_id=?
                AND population='approved-codes' AND enrollment_ends>?""", (study_id, now)).fetchone():
            raise ValueError("Expected an open or upcoming approved-codes study")
        added = 0
        for code in codes:
            row = db.execute("""SELECT subject FROM participant_codes WHERE code=? AND subject IS NOT NULL
                AND NOT EXISTS(SELECT 1 FROM revoked WHERE revoked.subject=participant_codes.subject)""",
                (code,)).fetchone()
            if not row:
                raise ValueError("Unknown or withdrawn participant code")
            added += db.execute("INSERT OR IGNORE INTO study_approvals VALUES(?,?)",
                                (study_id, row[0])).rowcount
    return {"new_approvals": added}


def eligible_build(db, subject, now, builds, *, allow_debug_history=False):
    # Use the latest real visit actually available before treatment. Multiple
    # visits at the same timestamp must agree on eligibility.
    latest = None
    eligible = False
    for occurred, raw in db.execute("SELECT occurred,payload FROM measurements WHERE subject=?", (subject,)):
        event = json.loads(raw)
        metadata = event.get("telemetry", {})
        has_debug_flag = metadata.get("debug") is True or metadata.get("qa") is True
        if has_debug_flag and not allow_debug_history:
            return False
        if event.get("dataset") == "synthetic" and not has_debug_flag:
            return False
        if (event.get("dataset") != "live" or event.get("kind") != "app_session_started"
                or not now - ROLLING_DAYS * DAY <= occurred <= now or (latest is not None and occurred < latest)):
            continue
        match = (metadata.get("classified") is True and metadata.get("qa") is False
                 and metadata.get("debug") is False and [event.get("app_version"), metadata.get("build_id")] in builds)
        eligible = eligible and match if latest == occurred else match
        latest = occurred
    return eligible


def lease(db, subject, now):
    # The code endpoint and the enrollment launch each hold BEGIN IMMEDIATE.
    row = db.execute("""SELECT s.id,a.arm,coalesce(a.assigned_at,s.starts),
            coalesce(a.assigned_at+r.duration_ms,s.ends)
        FROM studies s JOIN study_assignments a ON s.id=a.study_id
        LEFT JOIN rolling_studies r ON r.study_id=s.id WHERE a.subject=? AND s.starts<=? AND ?<s.ends""",
        (subject, now, now)).fetchone()
    if row:
        return dict(zip(("id", "arm", "starts_utc_ms", "ends_utc_ms"), row)) if row[2] <= now < row[3] else None
    config = db.execute("""SELECT s.id,r.duration_ms,r.population,r.versions,r.seed,r.next_position
        FROM studies s JOIN rolling_studies r ON r.study_id=s.id
        WHERE s.starts<=? AND ?<r.enrollment_ends""", (now, now)).fetchone()
    if not config:
        return None
    study_id, duration, population, versions, seed, position = config
    if population == "approved-codes" and not db.execute(
            "SELECT 1 FROM study_approvals WHERE study_id=? AND subject=?", (study_id, subject)).fetchone():
        return None
    # This pilot admits consent-verified respondents with a past debug record.
    # The latest real visit still has to be classified, non-debug and compatible.
    allow_history = population == "approved-codes" and study_id == SURVEY_DEBUG_HISTORY_AMENDMENT
    if not eligible_build(db, subject, now, json.loads(versions), allow_debug_history=allow_history):
        return None
    # The counter shares the allocation transaction. Withdrawal erases a row
    # but never reuses its place in the randomization sequence.
    pair_number = position // 2 + 1
    bit = hmac.digest(seed, ("arm/" + str(pair_number)).encode(), hashlib.sha256)[0] & 1
    arm = ARMS[bit ^ (position % 2)]
    db.execute("""INSERT INTO study_assignments(study_id,subject,pair_number,arm,assigned_at)
        VALUES(?,?,?,?,?)""", (study_id, subject, pair_number, arm, now))
    db.execute("UPDATE rolling_studies SET next_position=next_position+1 WHERE study_id=?", (study_id,))
    return {"id": study_id, "arm": arm, "starts_utc_ms": now, "ends_utc_ms": now + duration}


def assign_existing(db, study_id, now):
    """Start follow-up together for already registered, eligible installations."""
    with db:
        db.execute("BEGIN IMMEDIATE")
        config = db.execute("""SELECT seed FROM rolling_studies r JOIN studies s ON s.id=r.study_id
                WHERE s.id=? AND s.starts<=? AND ?<r.enrollment_ends""", (study_id, now, now)).fetchone()
        if not config:
            raise ValueError("Expected a recruiting rolling study")
        rows = db.execute("""SELECT subject FROM participant_codes c WHERE subject IS NOT NULL
            AND NOT EXISTS(SELECT 1 FROM revoked WHERE revoked.subject=c.subject)
            AND NOT EXISTS(SELECT 1 FROM study_assignments a WHERE a.study_id=? AND a.subject=c.subject)""",
            (study_id,)).fetchall()
        rows.sort(key=lambda row: hmac.digest(config[0], ("order/" + row[0]).encode(), hashlib.sha256))
        allocated = sum(lease(db, subject, now) is not None for subject, in rows)
    return {"new_assignments": allocated}


def assign(db, study_id, starts, ends, rows, seed, now):
    if not ID.fullmatch(study_id) or not now < starts or not 14*DAY <= ends-starts <= 90*DAY or len(seed) < 32:
        raise ValueError("Expected a future 14–90 day study, valid ID and private seed of at least 32 bytes")
    participants = []
    seen = set()
    for row in rows:
        if set(row) != {"code","score"} or not all(isinstance(value,str) for value in row.values()):
            raise ValueError("Expected two survey columns per row")
        code = row["code"].strip().upper()
        # One preregistered integer baseline score orders matched pairs.
        if len(code) != 4 or any(c not in ALPHABET for c in code) or code in seen or not re.fullmatch(r"-?[0-9]{1,9}", row["score"]):
            raise ValueError("Invalid or duplicate roster entry")
        seen.add(code)
        tie = hmac.digest(seed, ("order/"+study_id+"/"+code).encode(), hashlib.sha256)
        participants.append((int(row["score"]), tie, code))
    if len(seen) < 2:
        raise ValueError("At least two participants required")
    participants.sort()
    with db:
        db.execute("BEGIN IMMEDIATE")
        if db.execute("SELECT 1 FROM studies WHERE id=? OR (starts<? AND ends>?)", (study_id, ends, starts)).fetchone():
            raise ValueError("Study already exists or overlaps a frozen study")
        db.execute("INSERT INTO studies VALUES(?,?,?)", (study_id, starts, ends))
        for pos, (_, _, code) in enumerate(participants):
            pair = pos//2 + 1
            bit = hmac.digest(seed, ("arm/"+study_id+"/"+str(pair)).encode(), hashlib.sha256)[0] & 1
            arm = ARMS[bit ^ (pos % 2)]
            subject = db.execute("""SELECT subject FROM participant_codes WHERE code=? AND subject IS NOT NULL
                AND NOT EXISTS(SELECT 1 FROM revoked WHERE revoked.subject=participant_codes.subject)""", (code,)).fetchone()
            if not subject:
                raise ValueError("Roster contains an unregistered or withdrawn participant")
            db.execute("INSERT INTO study_assignments(study_id,subject,pair_number,arm) VALUES(?,?,?,?)",
                       (study_id, subject[0], pair, arm))
    return {"assigned": len(seen), "pairs": len(seen)//2, "unpaired": len(seen)%2}


def report(db, study_id, now):
    if (db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='rolling_studies'").fetchone()
            and db.execute("SELECT 1 FROM rolling_studies WHERE study_id=?", (study_id,)).fetchone()):
        from server import rolling_report
        return rolling_report.report(db, study_id, now)
    db.execute("BEGIN")
    bounds = db.execute("SELECT starts,ends FROM studies WHERE id=?", (study_id,)).fetchone()
    if not bounds:
        raise ValueError("Unknown study")
    starts, ends = bounds
    result = {}
    for arm in ARMS:
        assigned = {r[0] for r in db.execute("SELECT subject FROM study_assignments WHERE study_id=? AND arm=?", (study_id, arm))}
        tagged, tagged_visits, untagged_visits, completions = (set() for _ in range(4))
        shown, started = {}, {}
        dirty_sessions, dirty_decisions = set(), set()
        incomplete_subjects = set()
        for subject, occurred, payload, dropped, expired, storage_error, complete in db.execute("""
            SELECT m.subject,m.occurred,m.payload,q.dropped,q.expired,q.storage_error,q.complete_through
            FROM measurements m JOIN study_assignments a ON m.subject=a.subject
            LEFT JOIN measurement_quality q ON q.subject=m.subject AND q.collection_id=m.collection_id
            WHERE a.study_id=? AND a.arm=? AND m.occurred>=? AND m.occurred<? AND m.occurred<=?""",
            (study_id, arm, starts, ends, now)):
            e = json.loads(payload)
            if e["dataset"] != "live":
                continue
            t = e.get("telemetry", {})
            kind = e["kind"]
            session = (subject, e["session_key"])
            decision = (subject, e.get("decision_id",""))
            if t.get("classified") is not True or t.get("debug") is not False or t.get("qa") is not False:
                if session[1]: dirty_sessions.add(session)
                if decision[1]: dirty_decisions.add(decision)
                continue
            if dropped or expired or storage_error or not complete or complete < starts+14*DAY:
                incomplete_subjects.add(subject)
            valid_tag = (t.get("version"), t.get("study_id"), t.get("study_arm")) == (3, study_id, arm)
            if t.get("version") == 3 and not valid_tag:
                continue
            if starts+7*DAY <= occurred < starts+14*DAY and kind in ("app_session_started","study_app_session_started"):
                (tagged_visits if valid_tag else untagged_visits).add(session)
            if not valid_tag:
                continue
            tagged.add(subject)
            if kind == "activity_completed":
                completions.add(session)
            if kind == "focus_recommendation_shown":
                shown[decision] = min(shown.get(decision,occurred),occurred)
            if kind == "focus_recommendation_started":
                started[decision] = min(started.get(decision,occurred),occurred)
        completions -= dirty_sessions
        shown = {key:at for key,at in shown.items() if key not in dirty_decisions}
        matched = {key for key,at in started.items() if key in shown and shown[key] <= at}
        tagged_subjects = {s for s,_ in tagged_visits-dirty_sessions}
        untagged_subjects = {s for s,_ in untagged_visits-dirty_sessions}
        active = tagged_subjects | untagged_subjects
        observed = now >= starts+14*DAY
        result[arm] = dict(assigned=len(assigned), observed_tagged=len(tagged), no_tagged_events=len(assigned-tagged),
            week2_active_observed=len(active), week2_tagged_visit_subjects=len(tagged_subjects),
            week2_untagged_visit_subjects=len(untagged_subjects), week2_no_observed_visit=len(assigned-active),
            participants_with_incomplete_collection=len(incomplete_subjects),
            week2_observed_itt_rate=(len(active)/len(assigned) if assigned and observed else None),
            tagged_completed_sessions=len(completions), tagged_completers=len({s for s,_ in completions}),
            tagged_shown_decisions=len(shown), tagged_starts_after_matched_show=len(matched))
    control = result["control"]["week2_observed_itt_rate"]
    personalized = result["personalized"]["week2_observed_itt_rate"]
    difference = None if control is None or personalized is None else 100 * (personalized - control)
    return {"study":study_id, "starts_utc_ms":starts, "ends_utc_ms":ends, "as_of_utc_ms":now,
            "arms":result, "week2_observed_itt_difference_pp":difference}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("database",type=Path)
    parser.add_argument("study_id")
    commands = parser.add_subparsers(dest="command",required=True)
    add = commands.add_parser("assign")
    add.add_argument("roster",type=Path)
    add.add_argument("seed_file",type=Path)
    add.add_argument("starts_utc_ms",type=int)
    add.add_argument("ends_utc_ms",type=int)
    rolling = commands.add_parser("configure-rolling")
    rolling.add_argument("--starts", type=int, help="UTC epoch milliseconds (default: now)")
    rolling.add_argument("--population", choices=POPULATIONS, required=True)
    rolling.add_argument("--build", metavar=("APP_VERSION", "BUILD_ID"), nargs=2, action="append", required=True)
    approvals = commands.add_parser("approve-codes")
    approvals.add_argument("codes", type=Path, help="Owner-only file with a participant code per line")
    commands.add_parser("assign-existing")
    commands.add_parser("report")
    args = parser.parse_args()
    write = args.command != "report"
    now = int(time.time()*1000)
    with sqlite3.connect(args.database.resolve().as_uri()+"?mode="+("rw" if write else "ro"), uri=True) as db:
        if args.command == "configure-rolling":
            out = configure_rolling(db, args.study_id, args.starts if args.starts is not None else now,
                                    args.build, args.population, now)
        elif args.command == "approve-codes":
            if args.codes.stat().st_mode & 0o077:
                parser.error("Code list must have owner-only permissions")
            codes = [line.strip().upper() for line in args.codes.read_text(encoding="utf-8-sig").splitlines() if line.strip()]
            out = approve_codes(db, args.study_id, codes, now)
        elif args.command == "assign-existing":
            out = assign_existing(db, args.study_id, now)
        elif args.command == "assign":
            if any(p.stat().st_mode & 0o077 for p in (args.roster,args.seed_file)):
                parser.error("Private input files must have owner-only permissions")
            with args.roster.open(encoding="utf-8-sig",newline="") as source:
                rows = csv.DictReader(source)
                if rows.fieldnames != ["code","score"]:
                    parser.error("Expected exactly code,score")
                out = assign(db, args.study_id, args.starts_utc_ms, args.ends_utc_ms, rows, args.seed_file.read_bytes(), now)
        else:
            out = report(db, args.study_id, now)
    print(json.dumps(out))


if __name__ == "__main__":
    main()
