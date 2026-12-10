#!/usr/bin/env python3
"""Tests for the unity_skills.py CLI parameter sources: --params-file (UTF-8 JSON object, BOM or not, overridden
by key=value arguments) and --batch files written with a BOM, as Windows PowerShell 5.1 writes them.

    python3 -m unittest discover -s .github/scripts/tests -t .github/scripts/tests
"""
from __future__ import annotations

import contextlib
import importlib.util
import io
import json
import os
import sys
import tempfile
import threading
import types
import unittest
from unittest import mock
from urllib.parse import parse_qs, urlsplit

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
CLI = os.path.join(REPO, "SkillsForUnity", "unity-skills~", "scripts", "unity_skills.py")


def load_cli():
    # The client imports requests at module level; the CLI paths tested here never touch it.
    try:
        import requests  # noqa: F401
    except ImportError:
        sys.modules["requests"] = types.ModuleType("requests")
    spec = importlib.util.spec_from_file_location("unity_skills_under_test", CLI)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ParamsFileTests(unittest.TestCase):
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

    def test_same_action_shares_one_get_and_other_actions_run_concurrently(self):
        shared = {"path": ["String", None, "Exact scene path"]}
        get = {"mode": "SemiAuto", "flags": ["readOnly"], "params": {"includePrivate": ["Boolean", False]}}
        set_action = {"mode": "FullAuto", "flags": ["batchItems"], "approvalBehavior": "require",
                      "required": ["componentType"], "params": {"componentType": ["String", None, "Class name"]},
                      "batchOutputs": ["results", "successCount"]}
        component = {"name": "component", "doc": "skills/component/MODULE.md", "sharedParams": shared}
        scene = {"name": "scene", "actions": {"get": get}}
        fixture = {"get": self.payload([scene, {**component, "actions": {"get": get}}]),
                   "set": self.payload([{**component, "actions": {"set": set_action}}])}
        barrier = threading.Barrier(2, timeout=5)
        queries = []

        def read(reader, path):
            query = parse_qs(urlsplit(path).query)
            self.assertEqual(reader.url, self.client.url)
            self.assertEqual(reader._session.headers["X-Expect-Instance"], "Test_A1B2")
            self.assertIsNot(reader._session, self.client._session)
            self.assertEqual(urlsplit(path).path, "/skills/schema")
            self.assertEqual(query["wire"], ["v2"])
            action = query["action"][0]
            queries.append((action, query["names"][0]))
            barrier.wait()
            return self.response(fixture[action])

        with mock.patch.object(self.cli, "_get_with_retries", side_effect=read):
            result = self.cli.get_skill_signatures(["Component:Get", "scene:get", "component:set", "component:get"],
                                                   client=self.client)
        self.assertCountEqual(queries, [("get", "component,scene"), ("set", "component")])
        self.assertEqual(result["status"], "success")
        self.assertEqual(result["defaults"], fixture["get"]["defaults"])
        self.assertEqual(result["skills"], [{**component, "actions": {"get": get, "set": set_action}}, scene])
        self.assertEqual(fixture["get"]["skills"][1]["actions"], {"get": get})

    def test_full_output_keeps_raw_schema_and_reports_missing_and_refused_selectors(self):
        skill = {"name": "component", "actions": {"get": {"params": {"propertyPath": ["String"]}}}}
        raw = self.payload([skill])
        refused = {"errorCode": "INSTANCE_MISMATCH", "error": "another instance", "details": {"expected": "Test_A1B2"}}

        def read(reader, path):
            query = parse_qs(urlsplit(path).query)
            if "action" not in query:
                self.assertEqual(query["names"], ["component,missing"])
                return self.response(raw)
            return self.response(refused, ok=False)

        with mock.patch.object(self.cli, "_get_with_retries", side_effect=read) as fetch:
            result = self.cli.get_skill_signatures(["component:get", "component", "missing", "scene:save"],
                                                   full=True, client=self.client)
        self.assertEqual(fetch.call_count, 2)
        self.assertEqual(result["status"], "partial")
        self.assertEqual(result["responses"], [raw])
        self.assertEqual(result["errors"]["scene:save"], refused)
        self.assertIn("No visible signature", result["errors"]["missing"]["error"])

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


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
