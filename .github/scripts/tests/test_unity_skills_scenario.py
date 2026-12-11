#!/usr/bin/env python3
"""Exercise the one-shot scenario verifier through the Python transport."""
import contextlib
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest import mock
from urllib.parse import parse_qs, urlsplit

from test_unity_skills_cli import load_cli


class ScenarioVerificationTests(unittest.TestCase):
    def setUp(self):
        self.cli = load_cli()
        self.instance_id = "Verification_1"
        self.job_id = "scenario-1"
        self.session = mock.Mock(headers={})
        session_patch = mock.patch.object(self.cli.requests, "Session", return_value=self.session)
        session_patch.start()
        self.addCleanup(session_patch.stop)
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.input_file = Path(temporary.name) / "scenario.json"
        self.result_file = Path(temporary.name) / "evidence.json"
        self.scenario = {
            "executionMode": "play",
            "timeoutSeconds": 15,
            "filmstripPath": "Assets/Frames/strip.png",
            "steps": [
                {"kind": "capture_frame", "args": {"filename": "/tmp/frame.png"}},
                {"kind": "assert", "expected": None},
                {"kind": "wait_condition", "skill": "editor", "args": {"action": "get_state"},
                 "select": "frame", "expected": 23.5, "tolerance": 0.1},
            ],
        }
        self.preview = {"status": "dryRun", "wire": "v2", "valid": True, "dryRunToken": "preview_token",
                        "authorization": {"allowed": True}}
        self.accepted = {"status": "success", "result": {"status": "accepted", "jobId": self.job_id,
                                                        "waitUrl": "/jobs/scenario-1/wait"}}

    def response(self, data, status=200, origin=None):
        response = self.cli.requests.Response()
        response.status_code = status
        response.headers["X-Unity-Instance"] = self.instance_id if origin is None else origin
        response.encoding = "utf-8"
        response._content = json.dumps(data).encode("utf-8")
        return response

    def health(self):
        return self.response({"instanceId": self.instance_id, "currentMode": "bypass"})

    def queue_responses(self, *snapshots):
        self.session.post.side_effect = [self.response(self.preview), self.response(self.accepted)]
        self.session.get.side_effect = [self.health(), *snapshots]

    def terminal(self, complete=True):
        return {"jobId": self.job_id, "kind": "run_scenario", "status": "completed", "terminal": True,
                "resultData": {"passed": True, "logWindow": {"complete": complete, "logs": []}, "steps": [
                    {"index": 1, "kind": "assert", "expected": None, "actual": None, "tolerance": 0, "passed": True},
                    {"index": 2, "kind": "wait_condition", "expected": 23.5, "actual": 23.51,
                     "tolerance": 0.1, "passed": True},
                ]}}

    def run_cli(self, *options):
        self.input_file.write_text(json.dumps(self.scenario), encoding="utf-8-sig")
        argv = ["unity_skills.py", "--scenario", str(self.input_file), "--result-file", str(self.result_file), *options]
        stdout = io.StringIO()
        with mock.patch.object(sys, "argv", argv), contextlib.redirect_stdout(stdout):
            try:
                self.cli.main()
                code = 0
            except SystemExit as exc:
                code = exc.code
        return code, json.loads(stdout.getvalue())

    def test_cli_previews_then_submits_once_and_reads_the_pinned_job_across_reload(self):
        running = {"jobId": self.job_id, "status": "running", "terminal": False}
        compiling = self.response({"status": "error", "errorCode": "COMPILING", "retryStrategy": "wait_and_retry"}, 503)
        terminal = self.terminal()
        self.queue_responses(self.response(running), compiling, self.response(terminal))
        with mock.patch.object(self.cli.time, "sleep"), \
                mock.patch.object(self.cli, "_find_registry_entry", return_value={"port": 8099}) as lookup:
            code, summary = self.run_cli("--port", "8091", "--expect-instance", self.instance_id)
        lookup.assert_not_called()
        self.assertEqual(code, 0)
        self.assertEqual(summary["status"], "passed")
        self.assertTrue(summary["logCoverage"])
        self.assertEqual(summary["assertions"], terminal["resultData"]["steps"])
        self.assertNotIn("job", summary)

        preview, execution = self.session.post.call_args_list
        self.assertEqual(preview.args[0], "http://localhost:8091/skill/play_scenario?mode=dryRun&wire=v2")
        self.assertEqual(execution.args[0], "http://localhost:8091/skill/play_scenario?dryRunToken=preview_token")
        self.assertIs(preview.kwargs["data"], execution.kwargs["data"])
        self.assertEqual(json.loads(execution.kwargs["data"]), {**self.scenario, "action": "run"})
        self.assertFalse(execution.kwargs["allow_redirects"])
        self.assertEqual(self.session.headers["X-Expect-Instance"], self.instance_id)
        health, *polls = self.session.get.call_args_list
        self.assertEqual(health.args[0], "http://localhost:8091/health")
        self.assertEqual(len(polls), 3)
        for poll in polls:
            url = urlsplit(poll.args[0])
            self.assertEqual((url.port, url.path), (8091, "/jobs/scenario-1"))
            self.assertEqual(parse_qs(url.query), {"expectInstance": [self.instance_id]})
            self.assertFalse(poll.kwargs["allow_redirects"])
        evidence = json.loads(self.result_file.read_text())
        self.assertEqual(evidence["dryRun"], self.preview)
        self.assertEqual(evidence["execution"], self.accepted)
        self.assertEqual(evidence["job"], {**terminal, "_httpStatus": 200})

    def test_valid_preview_with_policy_refusal_is_saved_without_execution(self):
        refused = {**self.preview, "authorization": {"allowed": False, "blockedBy": "MODE_FORBIDDEN",
                                                     "hint": "This action requires an allowlist entry."}}
        self.session.get.return_value = self.health()
        self.session.post.return_value = self.response(refused)
        code, summary = self.run_cli("--url", "http://127.0.0.1:8093/", "--expect-instance", self.instance_id)
        self.assertEqual(code, 1)
        self.assertEqual(summary["phase"], "dryRun")
        self.assertEqual(summary["errorCode"], "MODE_FORBIDDEN")
        self.assertEqual(json.loads(self.result_file.read_text())["dryRun"], refused)
        self.session.post.assert_called_once()
        self.assertEqual(self.session.post.call_args.args[0],
                         "http://127.0.0.1:8093/skill/play_scenario?mode=dryRun&wire=v2")

    def test_preview_from_another_instance_never_submits(self):
        self.session.get.return_value = self.health()
        self.session.post.return_value = self.response(self.preview, origin="Other")
        client = self.cli.connect(port=8091, expect_instance=self.instance_id)
        report = client.verify_scenario(self.scenario)
        self.assertFalse(report["passed"])
        self.assertEqual(report["errorCode"], "INSTANCE_MISMATCH")
        self.session.post.assert_called_once()

    def test_execution_errors_preserve_server_details_and_never_retry(self):
        refusal = {"status": "error", "errorCode": "DRYRUN_REQUIRED", "error": "Token expired.",
                   "details": {"dryRunToken": "fresh-token"}}
        for reply in (self.response(refusal), self.cli.requests.exceptions.Timeout()):
            with self.subTest(reply=reply):
                self.session.post.reset_mock()
                self.session.get.reset_mock()
                self.session.get.return_value = self.health()
                self.session.post.side_effect = [self.response(self.preview), reply]
                client = self.cli.connect(port=8091, expect_instance=self.instance_id)
                report = client.verify_scenario(self.scenario, result_file=self.result_file)
                self.assertFalse(report["passed"])
                self.assertEqual(report["phase"], "execution")
                self.assertEqual(self.session.post.call_count, 2)
                self.session.get.assert_called_once()
                self.assertEqual(json.loads(self.result_file.read_text()), report)
                if isinstance(reply, Exception):
                    self.assertTrue(report["requestOutcomeUnknown"])
                else:
                    self.assertEqual(report["execution"], refusal)

    def test_missing_assertion_or_log_evidence_is_unverified(self):
        missing_step = self.terminal()
        missing_step["resultData"]["steps"].pop()
        for terminal in (missing_step, self.terminal(complete=False)):
            with self.subTest(terminal=terminal):
                self.queue_responses(self.response(terminal))
                client = self.cli.connect(port=8091, expect_instance=self.instance_id)
                report = client.verify_scenario(self.scenario)
                self.assertFalse(report["passed"])
                self.assertEqual(report["status"], "unverified")
                self.assertEqual(report["logCoverage"], terminal["resultData"]["logWindow"]["complete"])
                self.assertIs(report["assertions"][1]["passed"], True if terminal is not missing_step else None)

    def test_interrupted_snapshot_cannot_claim_a_pass(self):
        terminal = self.terminal()
        terminal["resultData"]["executionUncertain"] = True
        self.queue_responses(self.response(terminal))
        client = self.cli.connect(port=8091, expect_instance=self.instance_id)
        self.assertFalse(client.verify_scenario(self.scenario)["passed"])

    def test_default_poll_budget_includes_the_longest_supported_play_scenario(self):
        self.queue_responses()
        client = self.cli.connect(port=8091, expect_instance=self.instance_id)
        with mock.patch.object(client, "poll_job", return_value=self.terminal()) as poll:
            report = client.verify_scenario({**self.scenario, "timeoutSeconds": 600})
        self.assertTrue(report["passed"])
        self.assertGreater(poll.call_args.kwargs["timeout"], 300 + 600 + 60)

    def test_conflicting_explicit_action_is_rejected_before_preview(self):
        self.session.get.return_value = self.health()
        client = self.cli.connect(port=8091, expect_instance=self.instance_id)
        report = client.verify_scenario({**self.scenario, "action": "play_capture"})
        self.assertFalse(report["passed"])
        self.assertEqual(report["phase"], "input")
        self.session.post.assert_not_called()

    def test_failed_assertion_failed_step_and_logs_are_retained(self):
        terminal = self.terminal()
        terminal["status"] = "failed"
        result = terminal["resultData"]
        result.update(passed=False, error="Assertion failed.", lastConditionActual=22.5,
                      failureLogWindow={"complete": True, "logs": [{"severity": "Error", "message": "Frame stopped"}]})
        result["steps"][0].update(actual="unexpected", passed=False)
        result["steps"].pop()
        failure = {"kind": "capture_frame", "index": 0, "passed": False, "actual": {"error": "Camera is missing."}}
        result["steps"].append(failure)
        self.queue_responses(self.response(terminal))
        client = self.cli.connect(port=8091, expect_instance=self.instance_id)
        report = client.verify_scenario(self.scenario, result_file=self.result_file)
        self.assertFalse(report["passed"])
        self.assertEqual(report["status"], "failed")
        self.assertEqual(report["assertions"][0]["actual"], "unexpected")
        self.assertFalse(report["assertions"][0]["passed"])
        self.assertIsNone(report["assertions"][1]["passed"])
        self.assertEqual(report["failedSteps"], [failure])
        self.assertEqual(report["lastConditionActual"], 22.5)
        self.assertEqual(json.loads(self.result_file.read_text())["job"]["resultData"]["failureLogWindow"],
                         result["failureLogWindow"])

    def test_poll_timeout_exports_the_last_snapshot_without_replay(self):
        running = {"jobId": self.job_id, "status": "running", "currentStage": "step_2", "terminal": False}
        self.queue_responses(self.response(running), self.response(running))
        now = [0.0]

        def sleep(seconds):
            now[0] += seconds

        with mock.patch.object(self.cli.time, "monotonic", side_effect=lambda: now[0]), \
                mock.patch.object(self.cli.time, "sleep", side_effect=sleep):
            code, summary = self.run_cli("--port", "8091", "--expect-instance", self.instance_id,
                                         "--job-timeout", "0.25")
        self.assertEqual(code, 1)
        self.assertEqual(summary["status"], "timeout")
        self.assertEqual(summary["jobId"], self.job_id)
        evidence = json.loads(self.result_file.read_text())
        self.assertEqual(evidence["job"]["currentStage"], "step_2")
        self.assertTrue(evidence["job"]["_pollTimeout"])
        self.assertEqual(self.session.post.call_count, 2)

    def test_export_error_exits_nonzero_and_keeps_verified_status_in_stdout(self):
        self.result_file.mkdir()
        self.queue_responses(self.response(self.terminal()))
        code, report = self.run_cli("--port", "8091", "--expect-instance", self.instance_id)
        self.assertEqual(code, 1)
        self.assertTrue(report["passed"])
        self.assertIn("resultFileError", report)
        self.assertTrue(report["job"]["terminal"])
        self.assertEqual(set(self.result_file.parent.iterdir()), {self.result_file, self.input_file})


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
