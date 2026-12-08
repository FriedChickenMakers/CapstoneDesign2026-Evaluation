"""Loopback-only dashboard HTTP service. Mount behind an SSH tunnel or authenticated TLS."""
import argparse
import base64
import hashlib
import hmac
import os
from contextlib import closing
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import sqlite3
import stat
import time
from urllib.parse import parse_qs, urlsplit

from server import analytics, dashboard_view as view


def private_password(path):
    fd = os.open(str(path), os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    with os.fdopen(fd, "rb") as handle:
        meta = os.fstat(handle.fileno())
        if not stat.S_ISREG(meta.st_mode) or meta.st_mode & 0o077:
            raise ValueError("Use an owner-private regular dashboard password file.")
        password = handle.read(512).rstrip(b"\r\n")
    if not 32 <= len(password) <= 256 or not all(33 <= byte <= 126 for byte in password):
        raise ValueError("Use a 32–256 character printable dashboard password.")
    return password


def build_handler(database, password, *, demo=False, fixed_time=None):
    if demo == bool(database):
        raise ValueError("Select exactly one of demo or a database.")
    auth = b"Basic " + base64.b64encode(b"admin:" + password)
    alias_key = hmac.new(password, b"mind-garden-analytics-alias-v1", hashlib.sha256).digest()
    css = (Path(__file__).parent / "dashboard/site.css").read_bytes()

    class DashboardHandler(BaseHTTPRequestHandler):
        server_version = "GardenDashboard"
        sys_version = ""

        def setup(self):
            super().setup()
            self.connection.settimeout(8)

        def log_message(self, *args):
            pass

        def send_body(self, status, body, content_type="text/plain; charset=utf-8"):
            if isinstance(body, str):
                body = body.encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.send_header("Referrer-Policy", "no-referrer")
            self.send_header("Content-Security-Policy", "default-src 'none'; style-src 'self'; frame-ancestors 'none'; form-action 'none'; base-uri 'none'")
            if status == 401:
                self.send_header("WWW-Authenticate", 'Basic realm="Garden analytics", charset="UTF-8"')
            self.end_headers()
            if self.command != "HEAD":
                self.wfile.write(body)

        def do_GET(self):
            if not hmac.compare_digest(self.headers.get("Authorization", "").encode(), auth):
                self.send_body(401, "관리자 인증이 필요합니다.")
                return
            url = urlsplit(self.path)
            if url.path == view.BASE + "site.css":
                self.send_body(200, css, "text/css; charset=utf-8")
                return
            if url.path not in ("/", "/analytics", view.BASE):
                self.send_body(404, "페이지를 찾을 수 없습니다.")
                return
            try:
                params = parse_qs(url.query, keep_blank_values=True, max_num_fields=5)
                if not set(params) <= {"page", "id", "days", "p", "a"} or any(len(v) != 1 for v in params.values()):
                    raise ValueError()
                q = {k: v[0] for k, v in params.items()}
                days = int(q.get("days", 14))
                offset, alarm_offset = int(q.get("p", 1)), int(q.get("a", 1))
                if days not in (7, 14, 30) or min(offset, alarm_offset) < 1 or q.get("page", "") not in ("", "people"):
                    raise ValueError()
            except ValueError:
                self.send_body(400, "조회 조건을 확인해 주세요.")
                return
            try:
                if demo:
                    from server import analytics_demo
                    db = analytics_demo.sample_database()
                    now = analytics_demo.AS_OF
                else:
                    db = sqlite3.connect(database.resolve().as_uri()+"?mode=ro", uri=True, timeout=2)
                    now = fixed_time if fixed_time is not None else int(time.time()*1000)
                with closing(db):
                    db.execute("PRAGMA query_only=ON")
                    db.execute("BEGIN")
                    people = analytics.roster(db, alias_key)
                    alias = q.get("id")
                    if alias is not None:
                        if alias not in people:
                            self.send_body(404, "참여자를 찾을 수 없습니다.")
                            return
                        data = analytics.participant(db, people[alias], now, days)
                        page = view.individual_page(alias, people[alias], data, days, offset, alarm_offset, now, demo)
                    elif q.get("page") == "people":
                        page = view.people_page(people, now, demo)
                    else:
                        page = view.overview_page(people, analytics.overview(db, people, now), now, demo)
            except (sqlite3.Error, ValueError, KeyError, OSError):
                self.send_body(503, "분석 자료를 읽을 수 없습니다. 잠시 후 다시 확인해 주세요.")
                return
            self.send_body(200, page, "text/html; charset=utf-8")

        do_HEAD = do_GET

    return DashboardHandler


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--database", type=Path)
    source.add_argument("--demo", action="store_true")
    parser.add_argument("--password-file", type=Path, required=True)
    parser.add_argument("--port", type=int, default=8192)
    args = parser.parse_args()
    handler = build_handler(args.database, private_password(args.password_file), demo=args.demo)
    with ThreadingHTTPServer(("127.0.0.1", args.port), handler) as server:
        server.serve_forever()


if __name__ == "__main__":
    main()
