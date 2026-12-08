"""Apply one validated, complete affirmative survey-code snapshot from stdin."""
import argparse
import json
from pathlib import Path
import sqlite3
import sys
import time

from server import study
from server.participant_codes import ALPHABET


def reconcile(db, study_id, codes, now):
    if (not isinstance(codes, list) or len(codes) > 10000 or
            any(not isinstance(c, str) or len(c) != 4 or any(ch not in ALPHABET for ch in c)
                for c in codes) or len(set(codes)) != len(codes)):
        raise ValueError("Invalid validated code list")
    approved = set(codes)
    with db:
        db.execute("BEGIN IMMEDIATE")
        if not db.execute("""SELECT 1 FROM rolling_studies r JOIN studies s ON s.id=r.study_id
                WHERE r.study_id=? AND r.population='approved-codes' AND s.starts<=?
                AND r.enrollment_ends>?""", (study_id, now, now)).fetchone():
            raise ValueError("Expected a recruiting approved-codes study")
        matched = {s for c,s in db.execute("""SELECT code,subject FROM participant_codes
                    WHERE subject IS NOT NULL AND subject NOT IN (SELECT subject FROM revoked)""") if c in approved}
        before = {s for s, in db.execute("SELECT subject FROM study_approvals WHERE study_id=?", (study_id,))}
        db.executemany("DELETE FROM study_approvals WHERE study_id=? AND subject=?",
                       ((study_id, s) for s in before - matched))
        db.executemany("INSERT INTO study_approvals(study_id,subject) VALUES(?,?)",
                       ((study_id, s) for s in matched - before))
    # Both steps are idempotent. A retry after a process exit uses the same arms.
    outcomes = study.assign_existing(db, study_id, now)
    return {"approved": len(matched), "unmatched": len(approved)-len(matched),
            "removed_approvals": len(before-matched), **outcomes}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("database", type=Path)
    parser.add_argument("study_id")
    args = parser.parse_args()
    data = json.load(sys.stdin)
    with sqlite3.connect(args.database.resolve().as_uri()+"?mode=rw", uri=True, timeout=15) as db:
        print(json.dumps(reconcile(db,args.study_id,data,int(time.time()*1000))))


if __name__ == "__main__":
    main()
