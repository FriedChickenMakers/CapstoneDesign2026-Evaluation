"""Roster reader regression tests with synthetic, non-participant survey values."""
import importlib.util
from pathlib import Path
from unittest import TestCase

SPEC = importlib.util.spec_from_file_location("consent_reader",
    Path(__file__).resolve().parents[1] / "scripts" / "read-study-consented-codes.py")
reader = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(reader)


class ConsentReaderTests(TestCase):
    def setUp(self):
        self.source = dict(spreadsheet_id="synthetic", tab="form", gid=0, code_column="B",
                           consent_column="AA", code_header="code", consent_header="consent",
                           header_row=1, affirmative_value="yes")
        self.calls = []
        self.columns = {"B": {1:"code", 2:"AAAA", 4:"BBBB", 5:"CCCC", 6:"cccc", 7:"0000",
                              8:2222, 251:"DDDD", 502:"EEEE"},
                        "AA": {1:"consent", 2:"yes", 3:"yes", 5:"yes", 6:"no", 7:"yes",
                               8:"yes", 251:"yes", 502:"no"}}

    def fake(self, tool, **args):
        self.calls.append((tool, args))
        if tool == "get_file_metadata":
            return dict(id="synthetic", mime_type="application/vnd.google-apps.spreadsheet", modified_time="t1")
        if tool == "get_spreadsheet_metadata":
            return dict(spreadsheetId="synthetic", sheets=[dict(properties=dict(sheetId=0, title="form",
                        gridProperties=dict(rowCount=502, columnCount=27)))])
        first, last = args["range"].split(":")
        column = first.rstrip("0123456789")
        start, end = int(first[len(column):]), int(last[len(column):])
        values = [[self.columns[column][n]] if n in self.columns[column] else [] for n in range(start,end+1)]
        while values and not values[-1]:
            values.pop()
        return dict(range="'form'!"+args["range"], majorDimension="ROWS", values=values)

    def test_sparse_duplicate_numeric_and_multi_page(self):
        self.assertEqual(reader.read_codes(self.source, self.fake), ["2222","AAAA","DDDD"])

    def test_header_mismatch_and_moved_range(self):
        self.columns["AA"][1] = "moved header"
        with self.assertRaises(reader.ReadError):
            reader.read_codes(self.source,self.fake)
        self.columns["AA"][1] = "consent"
        def wrong(tool, **args):
            result = self.fake(tool, **args)
            if "range" in result: result["range"] = "'other'!B1:B250"
            return result
        with self.assertRaises(reader.ReadError):
            reader.read_codes(self.source,wrong)

    def test_concurrent_change_fails_without_returning_partial_roster(self):
        def edited(tool, **args):
            result = self.fake(tool, **args)
            if tool == "get_spreadsheet_metadata" and sum(t == tool for t,_ in self.calls) == 2:
                self.columns["AA"][2] = "no"
            return result
        with self.assertRaises(reader.ReadError):
            reader.read_codes(self.source,edited)
