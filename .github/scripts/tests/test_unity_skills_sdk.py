#!/usr/bin/env python3
"""Exercise the Python SDK's action selectors and response handling."""

import json
import unittest
from unittest import mock
from urllib.parse import parse_qs, urlsplit

from test_unity_skills_cli import load_cli


class SkillSdkTests(unittest.TestCase):
    def setUp(self):
        self.sdk = load_cli()
        self.editor = self.sdk.UnitySkills(url="http://localhost:8091", expect_instance="Editor_1", timeout=5)
        self.addCleanup(self.editor._session.close)

    def response(self, data, status=200):
        response = self.sdk.requests.Response()
        response.status_code = status
        response.headers["X-Unity-Instance"] = "Editor_1"
        response._content = json.dumps(data).encode("utf-8")
        return response

    def test_selected_call_uses_the_resource_url_and_equivalent_body(self):
        response = self.response({"status": "success", "result": {"value": "Lamp"}})
        with mock.patch.object(self.editor._session, "post", return_value=response) as post:
            explicit = self.editor.call("component", action="get", name="Lamp", timeout=7, dry_run_token="token")
            selected = self.editor.call("component:get", name="Lamp", timeout=7, dry_run_token="token")
            matching = self.editor.call(" Component:Get ", action=" GET ", name="Lamp", timeout=7, dry_run_token="token")
            with mock.patch.object(self.sdk, "_default_client", self.editor):
                default = self.sdk.call_skill("component:get", name="Lamp", timeout=7, dry_run_token="token")
        self.assertEqual([explicit, selected, matching, default], [{"success": True, "value": "Lamp"}] * 4)
        self.assertEqual(post.call_count, 4)
        self.assertEqual(post.call_args_list, [post.call_args_list[0]] * 4)
        self.assertEqual(post.call_args.args, ("http://localhost:8091/skill/component?dryRunToken=token",))
        self.assertEqual(json.loads(post.call_args.kwargs["data"]), {"action": "get", "name": "Lamp", "verbose": False})
        self.assertEqual(post.call_args.kwargs["timeout"], 7)

    def test_invalid_selected_calls_do_not_send_requests_or_discover_an_editor(self):
        cases = [(":get", {}, "RESOURCE:ACTION"), ("component:", {}, "RESOURCE:ACTION"),
                 ("component:get:set", {}, "RESOURCE:ACTION"), ("component/:get", {}, "RESOURCE:ACTION"),
                 ("component:get", {"action": "set"}, "action"), ("component:get", {"action": None}, "action"),
                 ("component:get", {"ACTION": "set"}, "action")]
        with mock.patch.object(self.editor._session, "post") as post, \
                mock.patch.object(self.sdk, "_get_default_client") as discover:
            for selector, args, error in cases:
                with self.subTest(selector=selector, args=args):
                    result = self.editor.call(selector, **args)
                    self.assertFalse(result["success"])
                    self.assertIn(error, result["error"])
                    self.assertEqual(self.sdk.call_skill(selector, **args), result)
        post.assert_not_called()
        discover.assert_not_called()

    def test_previews_use_the_same_action_selector_as_execution(self):
        for mode, preview in [("dryRun", self.editor.dry_run_skill), ("plan", self.editor.plan_skill)]:
            with self.subTest(mode=mode), mock.patch.object(
                    self.editor._session, "post", return_value=self.response({"status": "success", "valid": True}),
            ) as post:
                self.assertEqual(preview("script:create", scriptName="Receipt"),
                                 preview("script", action="create", scriptName="Receipt"))
                self.assertEqual(post.call_args_list, [post.call_args_list[0]] * 2)
                self.assertEqual(post.call_args.args, (f"http://localhost:8091/skill/script?mode={mode}",))
                self.assertEqual(json.loads(post.call_args.kwargs["data"]), {"action": "create", "scriptName": "Receipt"})
                rejected = preview("script:create", action="delete")
                self.assertEqual(rejected["status"], "error")
                self.assertIn("must match", rejected["error"])
                self.assertEqual(post.call_count, 2)

    def test_action_step_builds_native_arguments_without_discovery(self):
        with mock.patch.object(self.sdk, "_get_default_client") as discover:
            self.assertEqual(self.sdk.action_step("component:get", name="Lamp"),
                             {"skill": "component", "args": {"action": "get", "name": "Lamp"}})
            self.assertEqual(self.sdk.action_step("uitoolkit:uss_rule", selector=".lamp", action="uss_rule"),
                             {"skill": "uitoolkit", "args": {"action": "uss_rule", "selector": ".lamp"}})
            with self.assertRaisesRegex(ValueError, "RESOURCE:ACTION"):
                self.sdk.action_step("component", name="Lamp")
            with self.assertRaisesRegex(ValueError, "action"):
                self.sdk.action_step("component:get", action="set", name="Lamp")
        discover.assert_not_called()

    def test_signatures_batches_selectors_on_the_pinned_editor(self):
        component = {"name": "component", "doc": "skills/component/MODULE.md",
                     "sharedParams": {"name": {"type": "string"}},
                     "actions": {"get": {"required": ["componentType"], "outputs": ["properties"],
                                         "params": {"componentType": {"type": "string"}}}}}
        scene = {"name": "scene", "actions": {"save": {"approvalBehavior": "forbid", "riskLevel": "high"}}}
        payload = {"manifestType": "schema", "wire": "v2", "filtered": True, "summary": False,
                   "defaults": {"riskLevel": "low"}, "skills": [component, scene]}

        def read(reader, path):
            self.assertEqual(reader.url, self.editor.url)
            self.assertEqual(reader._session.headers["X-Expect-Instance"], "Editor_1")
            self.assertEqual(reader.timeout, self.editor.timeout)
            self.assertEqual(urlsplit(path).path, "/skills/schema")
            self.assertEqual(parse_qs(urlsplit(path).query), {
                "names": ["component:get,scene:save,scene:missing"], "wire": ["v2"], "notes": ["0"],
            })
            return self.response(payload)

        with mock.patch.object(self.sdk, "_get_with_retries", side_effect=read) as fetch, \
                mock.patch.object(self.sdk, "_get_default_client") as discover:
            result = self.editor.signatures("component:get", "scene:save", "scene:missing")
        fetch.assert_called_once()
        discover.assert_not_called()
        self.assertEqual(result, {"status": "partial", "wire": "v2", "defaults": payload["defaults"],
                                  "skills": [component, scene],
                                  "errors": {"scene:missing": {"error": "No visible signature for 'scene:missing'"}}})

    def test_signatures_preserves_a_refusal_for_each_selector(self):
        refusal = {"status": "error", "errorCode": "INSTANCE_MISMATCH", "error": "Wrong Editor",
                   "details": {"expected": "Editor_1"}}
        with mock.patch.object(self.sdk, "_get_with_retries", return_value=self.response(refusal, 409)) as fetch:
            result = self.editor.signatures("component:get", "scene:save")
        fetch.assert_called_once()
        self.assertEqual(result, {"status": "error", "skills": [],
                                  "errors": {"component:get": refusal, "scene:save": refusal}})

    def test_signatures_disallows_redirects_for_an_explicitly_fixed_endpoint(self):
        discovered = self.sdk.UnitySkills(url=self.editor.url, timeout=5)
        self.addCleanup(discovered._session.close)
        discovered._pin_instance({"id": "Editor_1"})
        redirect = self.response({}, 302)
        redirect.headers["Location"] = "http://localhost:8092/skills/schema"
        for editor, options in [(self.editor, {"allow_redirects": False}), (discovered, {})]:
            with self.subTest(options=options), mock.patch.object(
                self.sdk.requests.Session, "get", autospec=True, return_value=redirect,
            ) as get:
                result = editor.signatures("component:get")
                get.assert_called_once()
                session, url = get.call_args.args
                self.assertEqual(session.headers["X-Expect-Instance"], "Editor_1")
                self.assertEqual(urlsplit(url).netloc, "localhost:8091")
                self.assertEqual(get.call_args.kwargs, {"headers": None, "timeout": 5, **options})
                self.assertEqual(result["errors"]["component:get"]["httpStatus"], 302)

    def test_raw_call_preserves_the_original_response_and_job_receipt(self):
        failure = {"status": "error", "errorCode": "INVALID_PARAMETERS", "error": "Invalid value",
                   "results": [{"status": "error", "index": 0}]}
        accepted = {"status": "success", "result": {"jobId": "job-1", "waitUrl": "/jobs/job-1/wait"},
                    "timing": {"durationMs": 2}}
        with mock.patch.object(self.editor._session, "post", side_effect=[self.response(failure, 400),
                                                                         self.response(accepted)]) as post, \
                mock.patch.object(self.editor, "wait_for_job") as wait:
            self.assertEqual(self.editor.call("component:set", _raw_response=True), failure)
            self.assertEqual(self.editor.call("script:create", _raw_response=True, wait_for_job=True), accepted)
        self.assertEqual(post.call_count, 2)
        wait.assert_not_called()

    def test_raw_call_preserves_unknown_outcome_from_http_and_transport_failures(self):
        failure = {"status": "error", "errorCode": "TIMEOUT", "error": "Editor lost the request", "results": []}
        with mock.patch.object(self.editor._session, "post", side_effect=[
                self.response(failure, 504), self.sdk.requests.exceptions.Timeout,
        ]) as post:
            server_error = self.editor.call("scene:save", _raw_response=True)
            transport_error = self.editor.call("scene:save", _raw_response=True)
        self.assertEqual(post.call_count, 2)
        self.assertEqual(server_error, {**failure, "requestOutcomeUnknown": True})
        self.assertFalse(transport_error["success"])
        self.assertTrue(transport_error["requestOutcomeUnknown"])
        self.assertEqual(transport_error["transportError"], "timeout")

# Producer:Betsy
