#!/usr/bin/env python3
"""Tests for unity_skills.py CLI input files, result export, and signature discovery.

    python3 -m unittest discover -s .github/scripts/tests -t .github/scripts/tests
"""
from __future__ import annotations

import contextlib
import importlib.util
import io
import json
import os
from pathlib import Path
import sys
import tempfile
import types
import unittest
from unittest import mock
from urllib.parse import parse_qs, urlsplit

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
CLI = os.path.join(REPO, "SkillsForUnity", "unity-skills~", "scripts", "unity_skills.py")


def load_cli():
    # The client imports requests at module level. Transport tests use mock sessions.
    try:
        import requests  # noqa: F401
    except ImportError:
        sys.modules["requests"] = types.ModuleType("requests")
    spec = importlib.util.spec_from_file_location("unity_skills_under_test", CLI)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class CliInputAndResultTests(unittest.TestCase):
    def setUp(self):
        self.cli = load_cli()
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def write(self, name: str, data: bytes) -> str:
        path = os.path.join(self.tmp.name, name)
        with open(path, "wb") as f:
            f.write(data)
        return path

    def run_main(self, argv, **patches):
        out = io.StringIO()
        with mock.patch.object(sys, "argv", ["unity_skills.py"] + argv), contextlib.redirect_stdout(out):
            with contextlib.ExitStack() as stack:
                for name, value in patches.items():
                    stack.enter_context(mock.patch.object(self.cli, name, value))
                try:
                    self.cli.main()
                    code = 0
                except SystemExit as e:
                    code = e.code
        return code, out.getvalue()

    def test_reads_an_object_with_and_without_bom(self):
        body = json.dumps({"name": "Cube", "x": 1.5}).encode("utf-8")
        for data in (body, b"\xef\xbb\xbf" + body):
            params, error = self.cli._read_params_file(self.write("p.json", data))
            self.assertIsNone(error)
            self.assertEqual(params, {"name": "Cube", "x": 1.5})

    def test_rejects_non_objects_invalid_json_and_missing_files(self):
        for data in (b"[1, 2]", b"\"text\"", b"{not json"):
            params, error = self.cli._read_params_file(self.write("bad.json", data))
            self.assertIsNone(params)
            self.assertIn("--params-file", error)
        params, error = self.cli._read_params_file(os.path.join(self.tmp.name, "missing.json"))
        self.assertIsNone(params)
        self.assertIn("Cannot read --params-file", error)

    def test_key_value_arguments_override_file_keys(self):
        path = self.write("p.json", b"\xef\xbb\xbf" + json.dumps({"name": "FromFile", "y": 2}).encode("utf-8"))
        calls = []
        code, _ = self.run_main(["--params-file", path, "gameobject_create", "name=FromArgs"],
                                call_skill=lambda skill, **kw: calls.append((skill, kw)) or {"status": "success"})
        self.assertEqual(code, 0)
        self.assertEqual(calls, [("gameobject_create", {"dry_run_token": None, "name": "FromArgs", "y": 2})])

    def test_a_bad_params_file_fails_without_calling_the_skill(self):
        path = self.write("p.json", b"[]")
        calls = []
        code, out = self.run_main(["--params-file", path, "gameobject_create"],
                                  call_skill=lambda skill, **kw: calls.append(skill))
        self.assertEqual(code, 1)
        self.assertEqual(calls, [])
        self.assertIn("JSON object", json.loads(out)["error"])

    def test_batch_file_with_bom_is_read(self):
        steps = {"steps": [{"skill": "gameobject_find", "args": {"name": "A"}}]}
        path = self.write("b.json", b"\xef\xbb\xbf" + json.dumps(steps).encode("utf-8"))
        batches = []
        code, _ = self.run_main(["--batch", path],
                                execute_batch=lambda s, **kw: batches.append(s) or {"status": "completed"})
        self.assertEqual(code, 0)
        self.assertEqual(batches, [steps["steps"]])

    def test_batch_cli_forwards_wire_and_summary_options(self):
        path = self.write("b.json", b'{"steps":[]}')
        execute = mock.Mock(return_value={"status": "completed"})
        code, _ = self.run_main(["--batch", path, "--batch-wire", "v2", "--batch-summary"], execute_batch=execute)
        self.assertEqual(code, 0)
        execute.assert_called_once_with([], continue_on_error=None, diff=False, mode=None,
                                        dry_run_token=None, wire="v2", summary=True)

    def test_batch_result_file_keeps_order_and_prints_only_the_summary(self):
        batch_path = self.write("batch.json", b'{"steps":[]}')
        output_path = Path(self.tmp.name) / "batch-results.json"
        result = {"status": "completed", "mode": "execute", "executed": 2, "failed": 0, "results": [
            {"index": 0, "status": "success", "result": {"name": "First", "contents": "a" * 2000}},
            {"index": 1, "status": "success", "result": {"name": "Second", "contents": "b" * 2000}},
        ], "sceneDiff": {"modified": ["First", "Second"]}}
        execute = mock.Mock(return_value=result)
        code, output = self.run_main(["--batch", batch_path, "--result-file", str(output_path)], execute_batch=execute)
        execute.assert_called_once()
        self.assertEqual(code, 0)
        self.assertEqual(json.loads(output_path.read_text(encoding="utf-8")), result)
        self.assertEqual(json.loads(output), {"status": "completed", "mode": "execute", "executed": 2,
                                             "failed": 0, "resultFile": str(output_path)})
        self.assertEqual(len(output.splitlines()), 1)

    def test_skill_result_file_prints_the_accepted_job_receipt(self):
        output_path = Path(self.tmp.name) / "compile-results.json"
        receipt = {"status": "accepted", "success": True, "path": "Assets/Spin.cs",
                   "jobId": "compile-1", "waitUrl": "/jobs/compile-1?wait=90"}
        result = {"status": "success", "result": {**receipt, "serverAvailability": {"transient": True}}}
        call = mock.Mock(return_value=result)
        code, output = self.run_main(["script:create", "--result-file", str(output_path)], call_skill=call)
        call.assert_called_once()
        self.assertEqual(code, 0)
        self.assertEqual(json.loads(output_path.read_text(encoding="utf-8")), result)
        self.assertEqual(json.loads(output), {**receipt, "resultFile": str(output_path)})

    def test_batch_error_summary_keeps_step_identity_and_structured_diagnostics(self):
        batch_path = self.write("batch.json", b'{"steps":[]}')
        output_path = Path(self.tmp.name) / "batch-results.json"
        for status, first_status in (("partial", "success"), ("rolled_back", "rolled_back")):
            with self.subTest(status=status):
                error = {"status": "error", "errorCode": "TARGET_NOT_FOUND", "error": "Could not find Lamp",
                         "details": {"path": "Room/Lamp"}, "retryStrategy": "find_target_and_retry",
                         "instance": "Workshop@8091", "candidates": [{"path": "Room/Lamp Stand", "entityId": "Lamp_1"}]}
                result = {"status": status, "executed": 1, "failed": 1, "results": [
                    {"index": 0, "skill": "gameobject", "status": first_status,
                     "result": {"status": "success", "success": True, "data": "a" * 2000}},
                    {"index": 1, "skill": "component", "status": "error", "error": error},
                    {"index": 2, "skill": "scene", "status": "skipped"},
                ]}
                execute = mock.Mock(return_value=result)
                code, output = self.run_main(["--batch", batch_path, "--result-file", str(output_path)], execute_batch=execute)
                execute.assert_called_once()
                self.assertEqual(code, 1)
                self.assertEqual(json.loads(output_path.read_text(encoding="utf-8")), result)
                summary = json.loads(output)
                self.assertEqual(summary["status"], status)
                failures = [result["results"][1]]
                if first_status == "rolled_back":
                    failures.insert(0, {"index": 0, "skill": "gameobject", "status": "rolled_back"})
                self.assertEqual(summary["failedResults"], failures)
                self.assertNotIn("results", summary)
                self.assertNotIn("a" * 50, output)

    def test_nested_item_error_makes_result_file_mode_exit_nonzero(self):
        batch_path = self.write("batch.json", b'{"steps":[]}')
        output_path = Path(self.tmp.name) / "nested-results.json"
        failed_item = {"target": "Room/Lamp", "success": False, "error": "Missing component"}
        result = {"status": "completed", "executed": 1, "failed": 0, "results": [
            {"index": 0, "skill": "component", "status": "success",
             "result": {"success": False, "failCount": 1, "results": [{"success": True}, failed_item]}}
        ]}
        code, output = self.run_main(["--batch", batch_path, "--result-file", str(output_path)],
                                     execute_batch=mock.Mock(return_value=result))
        self.assertEqual(code, 1)
        self.assertEqual(json.loads(output_path.read_text(encoding="utf-8")), result)
        self.assertEqual(json.loads(output)["failedResults"][0]["failedResults"], [{**failed_item, "index": 1}])

    def test_write_failure_keeps_previous_file_and_prints_the_original_result_once(self):
        output_path = Path(self.tmp.name) / "results.json"
        output_path.write_text("previous result", encoding="utf-8")
        result = {"status": "success", "result": {"items": [{"name": "Lamp"}, {"name": "Desk"}]}}
        call = mock.Mock(return_value=result)
        stderr = io.StringIO()
        with contextlib.redirect_stderr(stderr), mock.patch.object(self.cli.os, "replace", side_effect=OSError("disk full")):
            code, output = self.run_main(["gameobject", "action=find", "--result-file", str(output_path)], call_skill=call)
        call.assert_called_once_with("gameobject", action="find", dry_run_token=None, _raw_response=True)
        self.assertEqual(code, 1)
        self.assertEqual(json.loads(output), result)
        self.assertIn("disk full", stderr.getvalue())
        self.assertIn(str(output_path), stderr.getvalue())
        self.assertEqual(output_path.read_text(encoding="utf-8"), "previous result")
        self.assertEqual(set(output_path.parent.iterdir()), {output_path})

    def test_without_result_file_preserves_legacy_response_and_exit_code_on_failure(self):
        batch_path = self.write("batch.json", b'{"steps":[]}')
        for argv, method, result in (
            (["component", "action=get"], "call_skill", {"success": False, "error": "missing"}),
            (["--batch", batch_path], "execute_batch", {"status": "partial", "failed": 1, "results": []}),
        ):
            with self.subTest(method=method):
                handle = mock.Mock(return_value=result)
                code, output = self.run_main(argv, **{method: handle})
                handle.assert_called_once()
                self.assertNotIn("_raw_response", handle.call_args.kwargs)
                self.assertEqual(code, 0)
                self.assertEqual(output, json.dumps(result, indent=2) + "\n")

    def test_pinned_export_commands_use_real_call_paths_and_keep_raw_item_errors(self):
        batch_path = self.write("batch.json", b'{"steps":[]}')
        output_path = Path(self.tmp.name) / "results.json"
        pin = "Pinned_1"
        item = {"success": False, "error": "Missing component", "target": "Desk"}
        raw_failure = {"status": "error", "errorCode": "SEMANTIC_INVALID", "error": "Batch items failed.",
                       "totalItems": 2, "successCount": 1, "failCount": 1,
                       "results": [{"success": True, "entityId": "Lamp_1"}, item]}
        refused = {"status": "error", "errorCode": "INSTANCE_MISMATCH", "error": "Reached a different Editor.",
                   "details": {"expected": pin, "actual": "Other_1"}}
        for argv, route, raw, code in (
            (["component", "action=set"], "/skill/component", raw_failure, 200),
            (["--batch", batch_path], "/skills/batch", refused, 409),
        ):
            with self.subTest(route=route):
                session = mock.Mock(headers={})
                session.get.return_value = mock.Mock(status_code=200, **{"json.return_value": {"instanceId": pin}})
                session.post.return_value = mock.Mock(status_code=code, headers={"X-Unity-Instance": pin},
                                                      **{"json.return_value": raw})
                with mock.patch.object(self.cli.requests, "Session", return_value=session), \
                        mock.patch.object(self.cli, "_find_registry_entry", return_value={"id": pin, "port": 8098}) as registry:
                    exit_code, output = self.run_main(["--port", "8091", "--expect-instance", pin,
                                                       "--result-file", str(output_path), *argv])
                registry.assert_not_called()
                session.post.assert_called_once()
                self.assertEqual(session.post.call_args.args[0], "http://localhost:8091" + route)
                self.assertFalse(session.post.call_args.kwargs["allow_redirects"])
                self.assertEqual(session.headers["X-Expect-Instance"], pin)
                self.assertEqual(exit_code, 1)
                self.assertEqual(json.loads(output_path.read_text(encoding="utf-8")), raw)
                summary = json.loads(output)
                self.assertEqual(summary["errorCode"], raw["errorCode"])
                if raw is raw_failure:
                    self.assertEqual(summary["failedResults"], [{**item, "index": 1}])
                else:
                    self.assertEqual(summary["details"], refused["details"])


class ScriptHelperTests(unittest.TestCase):
    def test_create_uses_the_action_endpoint_and_waits_for_its_job(self):
        cli = load_cli()
        client = mock.Mock()
        client.call.return_value = {"success": True, "jobId": "compile-1"}
        client.wait_for_job.return_value = {"status": "completed"}
        with mock.patch.object(cli, "_default_client", client):
            result = cli.create_script("Spin", content="class Spin {}", folder="Assets/Probe")
        client.call.assert_called_once_with("script", action="create", scriptName="Spin",
                                            content="class Spin {}", folder="Assets/Probe")
        client.wait_for_job.assert_called_once_with("compile-1", timeout=120.0)
        self.assertEqual(result["compilation"], {"status": "completed"})


class SignatureTests(unittest.TestCase):
    def setUp(self):
        self.cli = load_cli()
        self.client = self.cli.UnitySkills(url="http://localhost:8092", agent_id="signature-test", timeout=5)
        self.client._pin_instance({"id": "Test_A1B2"})
        self.addCleanup(self.client._session.close)

    def payload(self, entries):
        return {"manifestType": "schema", "wire": "v2", "filtered": True, "summary": False,
                "defaults": {"riskLevel": "low", "supportsDryRun": True}, "skills": entries}

    def response(self, payload, ok=True):
        return mock.Mock(ok=ok, status_code=200 if ok else 409, **{"json.return_value": payload})

    def test_mixed_actions_share_one_get_and_merge_selected_signatures(self):
        shared = {"path": ["String", None, "Exact scene path"]}
        get = {"mode": "SemiAuto", "flags": ["readOnly"], "params": {"includePrivate": ["Boolean", False]}}
        set_action = {"mode": "FullAuto", "flags": ["batchItems"], "approvalBehavior": "require",
                      "required": ["componentType"], "params": {"componentType": ["String", None, "Class name"]},
                      "batchOutputs": ["results", "successCount"]}
        component = {"name": "component", "doc": "skills/component/MODULE.md", "sharedParams": shared}
        scene = {"name": "scene", "actions": {"get": get}}
        fixture = self.payload([scene, {**component, "actions": {"get": get, "set": set_action}}])
        queries = []

        def read(reader, path):
            query = parse_qs(urlsplit(path).query)
            self.assertEqual(reader.url, self.client.url)
            self.assertEqual(reader._session.headers["X-Expect-Instance"], "Test_A1B2")
            self.assertIsNot(reader._session, self.client._session)
            self.assertEqual(urlsplit(path).path, "/skills/schema")
            self.assertEqual(query["wire"], ["v2"])
            self.assertNotIn("notes", query)
            self.assertNotIn("action", query)
            queries.append(query["names"][0])
            return self.response(fixture)

        with mock.patch.object(self.cli, "_get_with_retries", side_effect=read):
            result = self.cli.get_skill_signatures(["Component:Get", "scene:get", "component:set", "component:get"],
                                                   client=self.client)
        self.assertEqual(queries, ["component:get,scene:get,component:set"])
        self.assertEqual(result["status"], "success")
        self.assertEqual(result["defaults"], fixture["defaults"])
        self.assertEqual(result["skills"], [{**component, "actions": {"get": get, "set": set_action}}, scene])

    def test_full_output_keeps_raw_schema_and_reports_missing_and_refused_selectors(self):
        skill = {"name": "component", "actions": {"get": {"params": {"propertyPath": ["String"]}}}}
        raw = self.payload([skill])
        refused = {"errorCode": "INSTANCE_MISMATCH", "error": "another instance",
                   "details": {"expected": "Test_A1B2"}}

        def read(reader, path):
            query = parse_qs(urlsplit(path).query)
            if "action" not in query:
                self.assertEqual(query["names"], ["component,missing"])
                return self.response(raw)
            self.assertEqual(query["action"], ["save"])
            self.assertEqual(query["names"], ["scene"])
            return self.response(refused, ok=False)

        with mock.patch.object(self.cli, "_get_with_retries", side_effect=read) as fetch:
            result = self.cli.get_skill_signatures(["component:get", "component", "missing", "scene:save"],
                                                   full=True, client=self.client)
        self.assertEqual(fetch.call_count, 2)
        self.assertEqual(result["status"], "partial")
        self.assertEqual(result["responses"], [raw])
        self.assertEqual(result["errors"]["scene:save"], refused)
        self.assertIn("No visible signature", result["errors"]["missing"]["error"])

    def test_no_notes_uses_one_named_query_and_preserves_signature_fields(self):
        get = {"mode": "SemiAuto", "flags": ["readOnly"], "outputs": ["properties"],
               "params": {"includePrivate": {"type": "boolean", "default": False}}}
        set_action = {"mode": "FullAuto", "flags": ["batchItems"], "approvalBehavior": "require",
                      "required": ["componentType"], "params": {"items": {"type": "array"}},
                      "outputs": ["valueSet"], "batchOutputs": ["results"]}
        component = {"name": "component", "sharedParams": {"path": {"type": "string"}},
                     "actions": {"get": get, "set": set_action, "list": {}}}
        save = {"mode": "FullAuto", "risk": "high", "approvalBehavior": "forbid"}
        scene = {"name": "scene", "actions": {"save": save}}
        prefab = {"name": "prefab", "doc": "skills/prefab/MODULE.md", "actions": {"get_info": {}, "instantiate": {}}}
        xr = {"name": "xr", "actions": {"setup_rig": {"requiresPackages": ["com.unity.xr.interaction.toolkit"]}}}
        payload = self.payload([xr, prefab, scene, component])

        def read(reader, path):
            self.assertEqual(reader.url, self.client.url)
            self.assertEqual(reader._session.headers["X-Expect-Instance"], "Test_A1B2")
            self.assertEqual(urlsplit(path).path, "/skills/schema")
            self.assertEqual(parse_qs(urlsplit(path).query), {
                "names": ["component:get,component:set,scene:save,prefab,prefab:get_info,xr:setup_rig,component:hidden,missing"],
                "wire": ["v2"], "notes": ["0"],
            })
            return self.response(payload)

        with mock.patch.object(self.cli, "_get_with_retries", side_effect=read) as fetch:
            result = self.cli.get_skill_signatures([
                " Component:Get ", "component:set", "scene:save", "prefab", "prefab:get_info", "xr:setup_rig",
                "component:hidden", "missing", "component:get",
            ], client=self.client, notes=False)
        fetch.assert_called_once()
        self.assertEqual(result, {
            "status": "partial", "wire": "v2", "defaults": payload["defaults"],
            "skills": [{**component, "actions": {"get": get, "set": set_action}}, scene, prefab, xr],
            "errors": {selector: {"error": f"No visible signature for '{selector}'"}
                       for selector in ("component:hidden", "missing")},
        })

    def test_no_notes_full_output_preserves_original_short_envelope(self):
        raw = self.payload([{"name": "component", "actions": {"get": {"mode": "SemiAuto"}}}])
        with mock.patch.object(self.cli, "_get_with_retries", return_value=self.response(raw)) as fetch:
            result = self.cli.get_skill_signatures("component:get", client=self.client, full=True, notes=False)
        fetch.assert_called_once()
        self.assertEqual(result, {"status": "success", "responses": [raw]})

    def test_no_notes_preserves_rejections_without_legacy_fallback(self):
        for code in ("INSTANCE_MISMATCH", "MODE_RESTRICTED", "SURFACE_EXCLUDED", "UNKNOWN_PARAM"):
            with self.subTest(code=code):
                body = {"errorCode": code, "error": "Request refused", "details": {"reason": "kept"}}
                with mock.patch.object(self.cli, "_get_with_retries", return_value=self.response(body, ok=False)) as fetch:
                    result = self.cli.get_skill_signatures(["component:get", "scene:save"],
                                                           client=self.client, notes=False)
                fetch.assert_called_once()
                self.assertEqual(result, {"status": "error", "skills": [],
                                          "errors": {"component:get": body, "scene:save": body}})

    def test_bad_selector_stops_before_discovery(self):
        with mock.patch.object(self.cli, "_get_default_client") as find:
            result = self.cli.get_skill_signatures(["component:get,save"])
        find.assert_not_called()
        self.assertEqual(result["status"], "error")

    def test_ignores_an_unfiltered_schema_even_in_full_mode(self):
        payload = self.payload([{"name": "component"}])
        payload["filtered"] = False
        with mock.patch.object(self.cli, "_get_with_retries", return_value=self.response(payload)):
            result = self.cli.get_skill_signatures("component", full=True, client=self.client)
        self.assertEqual(result["status"], "error")
        self.assertEqual(result["responses"], [])
        self.assertIn("scoped v2 schema", result["errors"]["component"]["error"])

    def test_cli_prints_compact_full_response_and_fails_when_partial(self):
        reply = {"status": "partial", "responses": [], "errors": {"scene:save": {"error": "Hidden"}}}
        args = ["unity_skills.py", "--signatures", "component:get", "scene:save", "--full-signatures"]
        output = io.StringIO()
        with mock.patch.object(sys, "argv", args), contextlib.redirect_stdout(output), \
                mock.patch.object(self.cli, "get_skill_signatures", return_value=reply) as signatures:
            with self.assertRaises(SystemExit) as exit_info:
                self.cli.main()
        signatures.assert_called_once_with(["component:get", "scene:save"], full=True)
        self.assertEqual(exit_info.exception.code, 1)
        self.assertEqual(output.getvalue(), json.dumps(reply, separators=(",", ":")) + "\n")

    def test_cli_no_notes_forwards_the_option(self):
        reply = {"status": "success", "skills": []}
        args = ["unity_skills.py", "--signatures", "component:get", "scene:save", "--no-notes"]
        output = io.StringIO()
        with mock.patch.object(sys, "argv", args), contextlib.redirect_stdout(output), \
                mock.patch.object(self.cli, "get_skill_signatures", return_value=reply) as signatures:
            self.cli.main()
        signatures.assert_called_once_with(["component:get", "scene:save"], full=False, notes=False)
        self.assertEqual(output.getvalue(), json.dumps(reply, separators=(",", ":")) + "\n")

    def test_cli_no_notes_requires_signatures(self):
        output = io.StringIO()
        with mock.patch.object(sys, "argv", ["unity_skills.py", "--no-notes"]), contextlib.redirect_stderr(output):
            with self.assertRaises(SystemExit) as exit_info:
                self.cli.main()
        self.assertEqual(exit_info.exception.code, 2)
        self.assertIn("--no-notes requires --signatures", output.getvalue())


class CliConfigAndCapabilitiesTests(unittest.TestCase):
    def setUp(self):
        self.cli = load_cli()
        self.tmp = tempfile.TemporaryDirectory()

    def tearDown(self):
        self.tmp.cleanup()

    def write_cli_config(self, payload: dict) -> str:
        config_dir = Path(self.tmp.name) / "Library" / "UnitySkills"
        config_dir.mkdir(parents=True, exist_ok=True)
        (config_dir / "cli_config.json").write_text(json.dumps(payload), encoding="utf-8")
        return self.tmp.name

    def test_missing_or_disabled_cli_config_returns_none_and_disabled_capabilities(self):
        self.assertIsNone(self.cli.get_cli_config(self.tmp.name))
        caps = self.cli.get_cli_capabilities(self.tmp.name)
        self.assertFalse(caps["enabled"])
        self.assertFalse(caps["pipelineInstalled"])
        self.assertEqual(caps["pipelineVersion"], "")
        self.assertEqual(caps["projectPath"], os.path.abspath(self.tmp.name))
        self.assertTrue(all(v is False for v in caps["features"].values()))
        self.assertTrue(all(v is False for v in caps["effectiveFeatures"].values()))

        self.write_cli_config({"enabled": False, "cliPath": "/usr/local/bin/unity"})
        self.assertIsNone(self.cli.get_cli_config(self.tmp.name))
        self.assertFalse(self.cli.get_cli_capabilities(self.tmp.name)["enabled"])

    def test_legacy_cli_config_normalizes_pipeline_fields_and_new_feature_defaults(self):
        self.write_cli_config({
            "schemaVersion": 1,
            "enabled": True,
            "cliPath": "/Users/me/.unity/bin/unity",
            "cliVersion": "1.0.0-beta.17",
            "projectPath": "/stale/path/Project",
            "editorVersion": "6000.0.32f1",
            "features": {"coldStart": True, "openArgs": True, "cliTest": True},
        })
        cfg = self.cli.get_cli_config(self.tmp.name)
        self.assertIsNotNone(cfg)
        self.assertEqual(cfg["projectPath"], os.path.abspath(self.tmp.name))
        self.assertFalse(cfg["pipelineInstalled"])
        self.assertEqual(cfg["pipelineVersion"], "")
        self.assertEqual(cfg["features"], {
            "coldStart": True,
            "openArgs": True,
            "cliTest": True,
            "cliRun": False,
            "cliBuild": False,
            "assetsInspect": False,
            "pipelineReadEval": False,
            "playerDebug": False,
        })

    def test_capabilities_enforce_unity6_and_pipeline_installed_for_pipeline_features(self):
        base = {
            "schemaVersion": 1,
            "enabled": True,
            "cliPath": "/Users/me/.unity/bin/unity",
            "cliVersion": "1.0.0",
            "pipelineVersion": "1.0.1",
            "features": {
                "coldStart": True,
                "openArgs": True,
                "cliTest": True,
                "cliRun": False,
                "cliBuild": False,
                "assetsInspect": True,
                "pipelineReadEval": True,
                "playerDebug": True,
            },
        }
        # Unity 6 + pipelineInstalled=True enables all three new features.
        self.write_cli_config({**base, "editorVersion": "6000.3.9f1", "pipelineInstalled": True})
        caps_u6 = self.cli.get_cli_capabilities(self.tmp.name)
        self.assertTrue(caps_u6["enabled"])
        self.assertTrue(caps_u6["pipelineInstalled"])
        self.assertEqual(caps_u6["pipelineVersion"], "1.0.1")
        self.assertTrue(caps_u6["effectiveFeatures"]["assetsInspect"])
        self.assertTrue(caps_u6["effectiveFeatures"]["pipelineReadEval"])
        self.assertTrue(caps_u6["effectiveFeatures"]["playerDebug"])

        # Unity 2022.3 LTS or missing pipeline blocks pipelineReadEval and playerDebug, keeping assetsInspect.
        for editor_ver, installed in (("2022.3.62f2", True), ("6000.3.9f1", False)):
            with self.subTest(editor_ver=editor_ver, installed=installed):
                self.write_cli_config({**base, "editorVersion": editor_ver, "pipelineInstalled": installed})
                caps = self.cli.get_cli_capabilities(self.tmp.name)
                self.assertTrue(caps["features"]["pipelineReadEval"])
                self.assertTrue(caps["features"]["playerDebug"])
                self.assertTrue(caps["effectiveFeatures"]["assetsInspect"])
                self.assertFalse(caps["effectiveFeatures"]["pipelineReadEval"])
                self.assertFalse(caps["effectiveFeatures"]["playerDebug"])


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
