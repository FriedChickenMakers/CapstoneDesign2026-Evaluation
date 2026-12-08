#!/usr/bin/env python3
"""Read eligible codes from a private pre-survey through the signed-in Sheets connector.

Use only from the authorized local account. Pipe stdout directly to the restricted
roster consumer; diagnostics on stderr contain no response values.
"""
import argparse
from collections import Counter
from contextlib import contextmanager
import json
import os
from pathlib import Path
import re
import signal
import stat
import subprocess
import sys

CODE = re.compile(r"[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}")
CHUNK = 250


class ReadError(Exception):
    """Messages may appear in the operator log. Never include response content."""


def checked(condition, reason):
    if not condition:
        raise ReadError(reason)


@contextmanager
def connector():
    process = subprocess.Popen(["codex", "app-server", "--listen", "stdio://"],
                               stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                               stderr=subprocess.DEVNULL, text=True, start_new_session=True)
    serial = 0

    def send(message):
        process.stdin.write(json.dumps(message) + "\n")
        process.stdin.flush()

    def request(method, params):
        nonlocal serial
        serial += 1
        send({"id": serial, "method": method, "params": params})
        while True:
            line = process.stdout.readline()
            checked(line, "Connector closed before completing the request")
            response = json.loads(line)
            if "method" in response and "id" in response:
                raise ReadError("Connector requires interactive handling")
            if response.get("id") == serial:
                checked("result" in response and "error" not in response,
                        "Connector request failed at " + method)
                return response["result"]

    try:
        request("initialize", {"clientInfo": {"name": "capstone_study_roster", "version": "1"},
                               "capabilities": {"experimentalApi": True}})
        send({"method": "initialized"})
        thread = request("thread/start", {"ephemeral": True, "sandbox": "read-only"})["thread"]["id"]

        def call(name, **arguments):
            result = request("mcpServer/tool/call", {"threadId": thread, "server": "codex_apps",
                             "tool": "google_drive." + name, "arguments": arguments})
            checked(result.get("isError") is not True and isinstance(result.get("structuredContent"), dict),
                    "Connected Drive read failed at " + name)
            return result["structuredContent"]

        yield call
    finally:
        if process.poll() is None:
            os.killpg(process.pid, signal.SIGTERM)
            try:
                process.wait(5)
            except subprocess.TimeoutExpired:
                os.killpg(process.pid, signal.SIGKILL)
                process.wait()
        process.stdin.close()
        process.stdout.close()


def read_codes(source, call):
    file_id, tab = source["spreadsheet_id"], source["tab"]
    checked((source["code_column"], source["consent_column"], source["header_row"]) == ("B", "AA", 1),
            "Expected the approved two-column pre-survey layout")
    quoted_tab = "'" + tab.replace("'", "''") + "'"

    def version():
        metadata = call("get_file_metadata", fileId=file_id, fields="id,mimeType,modifiedTime,version")
        checked(metadata.get("id") == file_id and metadata.get("modified_time") and
                metadata.get("mime_type") == "application/vnd.google-apps.spreadsheet",
                "Source identity or modification time unavailable")
        return metadata["modified_time"], metadata.get("version")

    def snapshot():
        sheet = call("get_spreadsheet_metadata", spreadsheet_id=file_id)
        checked(sheet.get("spreadsheetId") == file_id, "Unexpected spreadsheet")
        tabs = [item["properties"] for item in sheet["sheets"]
                if item["properties"]["sheetId"] == source["gid"] and item["properties"]["title"] == tab]
        checked(len(tabs) == 1, "Source tab changed")
        grid = tabs[0]["gridProperties"]
        row_count = grid["rowCount"]
        checked(1 <= row_count <= 20000 and grid["columnCount"] >= 27, "Unsupported survey grid dimensions")
        columns = []
        for column, expected_header in [("B", source["code_header"]), ("AA", source["consent_header"])]:
            cells = []
            for first in range(1, row_count + 1, CHUNK):
                last = min(first + CHUNK - 1, row_count)
                bounds = f"{column}{first}:{column}{last}"
                page = call("get_spreadsheet_range", spreadsheet_id=file_id, sheet_name=quoted_tab,
                            range=bounds, value_render_option="UNFORMATTED_VALUE")
                checked(page.get("range") == quoted_tab + "!" + bounds and page.get("majorDimension") == "ROWS"
                        and isinstance(page.get("values"), list), "Unexpected range or missing grid data")
                rows = page["values"]
                checked(len(rows) <= last - first + 1, "Invalid range dimensions")
                for row in rows:
                    checked(isinstance(row, list) and len(row) <= 1, "Unexpected column count")
                    cells.append(row[0] if row and row[0] is not None else "")
                cells.extend([""] * (last - first + 1 - len(rows)))
            checked(cells[0] == expected_header, "Survey header changed")
            columns.append(cells[1:])
        return columns

    original_version = version()
    codes, consents = snapshot()
    checked([codes, consents] == snapshot() and original_version == version(),
            "Survey changed during collection; retry")
    normalized = [str(v).strip().upper() if type(v) in (str, int) else "" for v in codes]
    counts = Counter(normalized)
    return sorted(code for code, consent in zip(normalized, consents)
                  if CODE.fullmatch(code) and counts[code] == 1 and consent == source["affirmative_value"])


def on_timeout(*_):
    raise ReadError("Survey read timed out")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="owner-only survey source configuration")
    args = parser.parse_args()
    checked(not sys.stdout.isatty(), "Pipe output directly to the private roster consumer")
    with args.source.open() as stream:
        mode = os.fstat(stream.fileno())
        checked(stat.S_ISREG(mode.st_mode) and mode.st_uid == os.geteuid() and mode.st_mode & 0o077 == 0,
                "Source configuration must be a private owner-only regular file")
        source = json.load(stream)
    signal.signal(signal.SIGALRM, on_timeout)
    signal.alarm(180)
    try:
        with connector() as call:
            codes = read_codes(source, call)
    finally:
        signal.alarm(0)
    print(json.dumps(codes))


if __name__ == "__main__":
    try:
        main()
    except ReadError as exc:
        sys.exit(str(exc))
    except (OSError, KeyError, TypeError, ValueError, IndexError, subprocess.SubprocessError) as exc:
        sys.exit("Cannot read the survey safely (" + type(exc).__name__ + ")")
