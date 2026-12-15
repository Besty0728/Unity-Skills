#!/usr/bin/env python3
"""Instance-bound job recovery and unknown write outcomes, with no live Editor."""
import importlib.util
from pathlib import Path
import unittest
from unittest import mock

CLIENT = Path(__file__).resolve().parents[3] / "SkillsForUnity/unity-skills~/scripts/unity_skills.py"
spec = importlib.util.spec_from_file_location("job_recovery_client", CLIENT)
client_module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(client_module)


class JobRecoveryTests(unittest.TestCase):
    def setUp(self):
        self.client = client_module.UnitySkills.__new__(client_module.UnitySkills)
        self.client.url = "http://localhost:8090"
        self.client.timeout = 30
        self.client._expected_instance_id = "Original"
        self.client._session = mock.Mock()
        self.client._health_info = None

    def response(self, data, status=200):
        response = mock.Mock()
        response.json.return_value = data
        response.status_code = status
        return response

    def test_job_reads_follow_only_original_registry_instance_and_send_guard(self):
        self.client._session.get.return_value = self.response({"jobId": "j", "status": "running"})
        with mock.patch.object(client_module, "_find_registry_entry", return_value={"id": "Original", "port": 8093}) as lookup:
            self.client.get_job("j")
        lookup.assert_called_once_with("Original")
        args, kwargs = self.client._session.get.call_args
        self.assertEqual(args[0], "http://localhost:8093/jobs/j?expectInstance=Original")
        self.assertLessEqual(kwargs["timeout"], client_module.HEALTH_TIMEOUT)

    def test_summary_get_is_opt_in_and_stays_bound_to_the_original_instance(self):
        self.client._session.get.return_value = self.response({
            "jobId": "j", "status": "completed", "terminal": True,
            "resultData": {"summaryOnly": True, "passed": False,
                           "detailsUrl": "/jobs/j?summary=0"}})
        with mock.patch.object(client_module, "_find_registry_entry", return_value=None):
            result = self.client.get_job("j", summary=True)
        self.assertTrue(result["resultData"]["summaryOnly"])
        args, _ = self.client._session.get.call_args
        self.assertEqual(args[0], "http://localhost:8090/jobs/j?summary=1&expectInstance=Original")

    def test_wait_for_job_summary_propagates_without_losing_failure_evidence(self):
        snapshot = {
            "jobId": "j", "status": "failed", "terminal": True,
            "error": "Scenario failed", "resultData": {
                "summaryOnly": True, "passed": False,
                "steps": [{"index": 3, "passed": False, "actual": 2, "expected": 1}],
                "detailsUrl": "/jobs/j?summary=0"}}
        self.client.poll_job = mock.Mock(return_value=snapshot)
        result = self.client.wait_for_job("j", timeout=2, summary=True)
        self.client.poll_job.assert_called_once_with("j", interval=0.5, timeout=2, summary=True)
        self.assertFalse(result["success"])
        self.assertEqual(result["details"]["steps"][0]["actual"], 2)
        self.assertEqual(result["details"]["detailsUrl"], "/jobs/j?summary=0")

    def test_poll_job_requests_summary_on_every_read_and_keeps_timeout_metadata(self):
        self.client.get_job = mock.Mock(side_effect=[
            {"jobId": "j", "status": "running", "terminal": False},
            {"jobId": "j", "status": "completed", "terminal": True,
             "resultData": {"summaryOnly": True, "compiled": True}}])
        with mock.patch.object(client_module.time, "sleep"):
            result = self.client.poll_job("j", timeout=1, summary=True)
        self.assertTrue(result["resultData"]["summaryOnly"])
        self.assertTrue(all(call.kwargs["summary"] for call in self.client.get_job.call_args_list))

    def test_module_job_wrappers_expose_summary_option(self):
        proxy = mock.Mock()
        with mock.patch.object(client_module, "_get_default_client", return_value=proxy):
            client_module.get_job("j", summary=True)
            client_module.wait_for_job("j", timeout=3, summary=True)
            client_module.poll_job("j", interval=1, timeout=4, summary=True)
        proxy.get_job.assert_called_once_with("j", summary=True)
        proxy.wait_for_job.assert_called_once_with("j", timeout=3, summary=True)
        proxy.poll_job.assert_called_once_with("j", interval=1, timeout=4, on_progress=None, summary=True)

    def test_old_server_summary_fallback_bounds_result_and_keeps_detail_reference(self):
        self.client._read_job = mock.Mock(return_value={
            "jobId": "j", "kind": "unknown_future_kind", "status": "completed", "terminal": True,
            "resultData": {
                "passed": False, "error": "x" * 3000,
                "steps": [{"passed": False, "actual": "a" * 3000, "expected": 1}] * 80,
                "largeUnknownField": ["unused"] * 5000,
            }})
        result = self.client.get_job("j", summary=True)
        compact = result["resultData"]
        self.assertTrue(compact["summaryOnly"])
        self.assertFalse(compact["passed"])
        self.assertEqual(len(compact["steps"]), 20)
        self.assertTrue(compact["truncated"])
        self.assertNotIn("largeUnknownField", compact)
        self.assertIn("expectInstance=Original", compact["detailsUrl"])

    def test_old_server_large_logs_cannot_hide_failed_step_or_log_coverage(self):
        result_data = {"diagnostics": [list(range(100))] * 100, "passed": False,
                       "logWindow": {"logs": ["x"] * 100, "complete": False},
                       "steps": [{"passed": False, "actual": 40, "expected": 39}]}
        compact = self.client._compact_job_snapshot({"jobId": "j", "resultData": result_data})["resultData"]
        self.assertFalse(compact["passed"])
        self.assertEqual(compact["steps"], result_data["steps"])
        self.assertEqual(compact["logWindow"], {"complete": False})
        self.assertTrue(compact["truncated"])

    def test_compact_job_preserves_async_job_kinds_and_never_starves_errors_or_compilation(self):
        # 1. Test runner job (status="completed" with failing tests)
        test_snap = {"jobId": "t", "kind": "test", "status": "completed", "resultData": {
            "totalTests": 5, "passedTests": 3, "failedTests": 2, "skippedTests": 0,
            "failedTestNames": ["A.Fail1", "A.Fail2"],
            "failedTestDetails": [{"name": "A.Fail1", "message": "boom"}],
        }}
        tc = self.client._compact_job_snapshot(test_snap)["resultData"]
        self.assertEqual(tc["failedTests"], 2)
        self.assertEqual(tc["failedTestNames"], ["A.Fail1", "A.Fail2"])
        self.assertEqual(tc["failedTestDetails"][0]["message"], "boom")

        # 2. Many large failed steps must not starve error, compilation, or lastConditionActual
        scen_snap = {"jobId": "s", "kind": "run_scenario", "status": "failed", "resultData": {
            "passed": False,
            "steps": [{"passed": False, **{f"k{i}": i for i in range(15)}} for _ in range(30)],
            "error": "Timed out waiting for condition",
            "compilation": {"success": False, "errorCount": 1},
            "lastConditionActual": {"hp": 7},
            "unknownFutureField": [1, 2, 3],
        }}
        sc = self.client._compact_job_snapshot(scen_snap)["resultData"]
        self.assertEqual(sc["error"], "Timed out waiting for condition")
        self.assertEqual(sc["compilation"]["errorCount"], 1)
        self.assertEqual(sc["lastConditionActual"], {"hp": 7})
        self.assertIn("unknownFutureField", sc["omittedFields"])
        self.assertTrue(sc["truncated"])

        # 3. Component invoke keeps returnValue and exception
        inv_snap = {"jobId": "c", "kind": "component_invoke", "status": "failed", "resultData": {
            "returnValue": 99, "signature": "Int32 Ping()",
            "exception": {"type": "System.Exception", "message": "bad"},
        }}
        ic = self.client._compact_job_snapshot(inv_snap)["resultData"]
        self.assertEqual(ic["returnValue"], 99)
        self.assertEqual(ic["exception"]["type"], "System.Exception")

    def test_scenario_summary_mode_passes_through_without_client_truncation_and_rejects_invalid_strings(self):
        payload = {
            "jobId": "sc", "kind": "run_scenario", "status": "completed", "terminal": True,
            "resultData": {
                "passed": True,
                "steps": [{"index": 0, "kind": "assert", "passed": True, "actual": 40, "expected": 40}],
                "logWindow": {"complete": True, "omittedLogCount": 2},
                "summaryOnly": True,
                "detailsUrl": "/jobs/sc?summary=0",
            },
        }
        self.client._session.get.return_value = self.response(payload)
        with mock.patch.object(client_module, "_find_registry_entry", return_value=None):
            result = self.client.get_job("sc", summary="scenario")
        args, _ = self.client._session.get.call_args
        self.assertEqual(args[0], "http://localhost:8090/jobs/sc?summary=scenario&expectInstance=Original")
        self.assertEqual(result["resultData"]["steps"][0]["actual"], 40)

        # Even if server did not set summaryOnly (e.g., failed scenario), summary="scenario" must not strip steps.
        failed_payload = {
            "jobId": "sc2", "kind": "run_scenario", "status": "failed", "terminal": True,
            "resultData": {
                "passed": False,
                "steps": [{"index": 0, "kind": "assert", "passed": True, "actual": 40, "expected": 40},
                          {"index": 1, "kind": "assert", "passed": False, "actual": 39, "expected": 40}],
            },
        }
        self.client._session.get.return_value = self.response(failed_payload)
        with mock.patch.object(client_module, "_find_registry_entry", return_value=None):
            failed_result = self.client.get_job("sc2", summary="scenario")
        self.assertEqual(len(failed_result["resultData"]["steps"]), 2)

        with self.assertRaises(ValueError):
            self.client.get_job("sc", summary="invalid_mode")
        with self.assertRaises(ValueError):
            self.client.wait_for_job("sc", summary="invalid_mode")

    def test_summary_wait_does_not_fetch_full_report_or_duplicate_result_in_snapshot(self):
        self.client.call = mock.Mock()
        self.client.poll_job = mock.Mock(return_value={
            "jobId": "j", "status": "completed", "terminal": True, "reportId": "r",
            "resultData": {"summaryOnly": True, "passed": True}})
        result = self.client.wait_for_job("j", summary=True)
        self.assertEqual(result["details"], {"summaryOnly": True, "passed": True})
        self.assertNotIn("resultData", result["snapshot"])
        self.client.call.assert_not_called()

    def test_exact_instance_lookup_does_not_fall_back_to_another_project_entry(self):
        with mock.patch.object(client_module, "_registry_entries", return_value=[{"id": "Other", "path": "/project", "port": 8090}]):
            self.assertIsNone(client_module._find_registry_entry("Original", "/project"))

    def test_transport_timeout_preserves_last_phase_and_snapshot(self):
        clock = [0.0]
        snapshots = iter([
            {"jobId": "j", "status": "waiting_domain_reload", "currentStage": "reload_pending", "terminal": False},
            {"success": False, "transportError": "connection", "error": "Cannot connect"}])
        self.client.get_job = mock.Mock(side_effect=lambda *a, **k: next(snapshots))
        def sleep(seconds):
            clock[0] += seconds
        with mock.patch.object(client_module.time, "monotonic", side_effect=lambda: clock[0]), mock.patch.object(client_module.time, "sleep", side_effect=sleep):
            result = self.client.poll_job("j", interval=1, timeout=1)
        self.assertTrue(result["_pollTimeout"])
        self.assertEqual(result["currentStage"], "reload_pending")
        self.assertEqual(result["lastTransportError"]["transportError"], "connection")
        self.assertEqual(self.client.get_job.call_count, 2)
        self.assertLessEqual(self.client.get_job.call_args.kwargs["_timeout"], 0.01)

    def test_poll_retries_read_only_503_then_completes(self):
        self.client.get_job = mock.Mock(side_effect=[
            {"status": "error", "errorCode": "COMPILING", "retryStrategy": "wait_and_retry", "_httpStatus": 503},
            {"jobId": "j", "status": "completed", "terminal": True}])
        with mock.patch.object(client_module.time, "sleep"):
            result = self.client.poll_job("j", timeout=1)
        self.assertEqual(result["status"], "completed")
        self.client._session.post.assert_not_called()

    def test_temporary_non_json_responses_retry_get_then_return_terminal_result(self):
        for status in (200, 502, 503, 504):
            with self.subTest(status=status):
                transient = self.response(None, status=status)
                transient.json.side_effect = ValueError("HTML or empty response during reload")
                done = {"jobId": "j", "status": "completed", "terminal": True,
                        "resultData": {"compilation": {"compiled": True, "domainLoaded": True}}}
                self.client._session.get.side_effect = [transient, self.response(done)]
                self.client._session.get.reset_mock()
                with mock.patch.object(client_module, "_find_registry_entry", return_value=None), mock.patch.object(client_module.time, "sleep"):
                    result = self.client.wait_for_job("j", timeout=1)
                self.assertTrue(result["success"])
                self.assertTrue(result["details"]["compilation"]["domainLoaded"])
                self.assertEqual(self.client._session.get.call_count, 2)
                self.client._session.post.assert_not_called()

    def test_non_json_not_found_is_a_terminal_error_without_retries(self):
        response = self.response(None, status=404)
        response.json.side_effect = ValueError("Not found")
        self.client._session.get.return_value = response
        with mock.patch.object(client_module, "_find_registry_entry", return_value=None):
            result = self.client.poll_job("j", timeout=1)
        self.assertFalse(result["retryable"])
        self.client._session.get.assert_called_once()

    def test_write_is_not_replayed_after_unknown_transport_timeout(self):
        self.client._post_skill = mock.Mock(side_effect=client_module.requests.exceptions.Timeout())
        with mock.patch.object(client_module.time, "sleep") as sleep:
            result = self.client._post_skill_with_retries("script_create", {}, _retries=10)
        self.assertFalse(result["ok"])
        self.assertTrue(result["transport_error"]["requestOutcomeUnknown"])
        self.client._post_skill.assert_called_once()
        sleep.assert_not_called()


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
