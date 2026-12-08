"""Short survey join codes. Never credentials and never derived from bearer tokens."""
import secrets

ALPHABET = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"


def initialize(db):
    db.execute("""CREATE TABLE IF NOT EXISTS participant_codes (
        code TEXT PRIMARY KEY, subject TEXT UNIQUE,
        CHECK(length(code) = 4))""")


def allocate(db, subject, error, expected_code=None):
    # Caller has committed retention work. Serialize across all service processes;
    # a check followed by an unprotected insert would race on first registration.
    db.execute("BEGIN IMMEDIATE")
    if db.execute("SELECT 1 FROM revoked WHERE subject=?", (subject,)).fetchone():
        raise error(403, "enrollment_revoked")
    row = db.execute("SELECT code FROM participant_codes WHERE subject=?", (subject,)).fetchone()
    if expected_code is not None:
        if not isinstance(expected_code,str) or len(expected_code) != 4 or any(c not in ALPHABET for c in expected_code):
            raise error(400, "invalid_participant_code")
        if row is None or row[0] != expected_code:
            raise error(409, "participant_code_conflict")
    if row:
        return {"participant_code": row[0]}
    for _ in range(128):
        code = "".join(secrets.choice(ALPHABET) for _ in range(4))
        inserted = db.execute("INSERT OR IGNORE INTO participant_codes(code,subject) VALUES (?,?)",
                              (code, subject)).rowcount
        if inserted:
            return {"participant_code": code}
    # Bounded retry: never hang or reuse another participant's code on exhaustion.
    raise error(503, "participant_code_unavailable", retry_after=60)


def withdraw(db, subject):
    # Remove the survey linkage but keep the code reserved, so an old survey
    # cannot later be attributed to a different installation.
    db.execute("UPDATE participant_codes SET subject=NULL WHERE subject=?", (subject,))
