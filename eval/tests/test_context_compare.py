import csv
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from context_compare import compare, read_run


class ContextCompareTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)

    def write(self, filename, rows):
        with (self.root / filename).open("w", newline="", encoding="utf-8-sig") as f:
            writer = csv.DictWriter(f, fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)

    def run_data(self, cases, duplicate=False, **changes):
        sessions, checks = [], []
        for rep, (passed, wire, tool) in enumerate(cases, 1):
            base = dict(slot=str(rep), arm="trial", group="example", rep=rep)
            session = dict(base, n=1, initial_state="abc", token_preset="full", rc=0, http=1,
                           bytes=wire, tool_body_o200k=tool, input=120, cached=20, uncached=100, output=5)
            session["pass"] = int(passed)
            session.update(changes)
            sessions.append(session)
            checks.append(dict(base, id="task", ok=str(passed).lower(), evidence="true"))
        self.write("sessions.csv", sessions)
        self.write("checks.csv", checks + checks[:1] if duplicate else checks)
        return read_run(self.root, "trial")

    def test_wire_savings_and_offsetting_gains_do_not_hide_regressions(self):
        old = self.run_data([(True, 1000, 100), (False, 1000, 100)])
        new = self.run_data([(False, 1, 120), (True, 1, 120)])
        report = compare(old, new)
        self.assertEqual(report["passed"], [1, 1])
        self.assertEqual(report["lost"], [("example", "1", "task")])
        self.assertFalse(report["all_previous_checks_retained"])
        self.assertEqual(report["metrics"]["bytes"]["total_change_pct"], -99.9)
        self.assertEqual(report["metrics"]["tool_body_o200k"]["median_pair_pct"], 20)
        self.assertFalse(report["tool_median_down_20pct"])

    def test_require_all_rejects_even_a_shared_failure_and_preserves_the_report(self):
        script = Path(__file__).resolve().parents[1] / "context_compare.py"
        command = [sys.executable, "-B", str(script), "--before", str(self.root), "--before-arm", "trial",
                   "--after", str(self.root), "--after-arm", "trial"]
        self.run_data([(False, 3, 5)])
        result = subprocess.run(command + ["--require-all"], capture_output=True, text=True)
        self.assertEqual(result.returncode, 1, result.stderr)
        report = json.loads(result.stdout)
        self.assertTrue(report["all_previous_checks_retained"])
        self.assertFalse(report["all_candidate_checks_passed"])
        self.assertEqual(report["failed_candidate_checks"], [["example", "1", "task"]])
        self.assertEqual(subprocess.run(command, capture_output=True).returncode, 0)
        self.run_data([(True, 3, 5)])
        result = subprocess.run(command + ["--require-all"], capture_output=True, text=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(json.loads(result.stdout)["all_candidate_checks_passed"])

    def test_uses_paired_median_and_rejects_undefined_budget(self):
        old = self.run_data([(True, 4, n) for n in (10, 10, 100)])
        new = self.run_data([(True, 5, n) for n in (8, 8, 200)])
        self.assertTrue(compare(old, new)["tool_median_down_20pct"])
        zero = self.run_data([(True, 0, n) for n in (10, 10, 0)])
        report = compare(zero, new)
        self.assertFalse(report["tool_median_down_20pct"])
        self.assertIsNone(report["metrics"]["bytes"]["total_change_pct"])

    def test_rejects_missing_duplicated_or_incomparable_data(self):
        cases = [(True, 1, 1)]
        before = self.run_data(cases)
        for options in (dict(duplicate=True), dict(uncached=0), dict(n=2), dict(rc=1),
                        dict(initial_state="different"), dict(token_preset="maximum")):
            with self.subTest(options=options), self.assertRaises(ValueError):
                compare(before, self.run_data(cases, **options))
        with self.assertRaises(ValueError):
            compare(before, self.run_data(cases * 2))

# Producer:Betsy
