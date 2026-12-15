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

    def test_recommendation_notes_are_explicit_and_keep_repeated_intents(self):
        payload = {"wire": "v2", "intents": [{"results": []}], "schemas": {}}
        with mock.patch.object(self.sdk, "_default_client", self.editor), \
                mock.patch.object(self.sdk, "_get_with_retries", return_value=self.response(payload)) as fetch:
            for kwargs, expected in [
                ({"wire": "v2", "include_schema": True}, None),
                ({"wire": "v2", "include_schema": True, "notes": False}, ["0"]),
                ({"wire": "v2", "notes": False}, None),
                ({"include_schema": True, "notes": False}, None),
            ]:
                intents = ["create a cube", "change rigidbody mass"]
                result = self.sdk.find_skills(intents, top_n=3, schema_scope="top", **kwargs)
                self.assertEqual(result, payload)
                client, url = fetch.call_args.args
                self.assertIs(client, self.editor)
                query = parse_qs(urlsplit(url).query)
                self.assertEqual(query["intent"], intents)
                self.assertEqual(query["schemaScope"], ["top"])
                self.assertEqual(query.get("notes"), expected)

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
                "names": ["component:get,scene:save,scene:missing"], "wire": ["v2"],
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

    def test_default_signature_query_combines_mixed_action_selectors_once(self):
        material = {"name": "material", "sharedParams": {"name": {"type": "string"}},
                    "actions": {"create": {"required": ["name"], "params": {"name": {"type": "string"}}}}}
        physics = {"name": "physics", "actions": {"material": {"required": ["name"]}}}
        scene = {"name": "scene", "actions": {"get_info": {"outputs": ["path"]}}}
        payload = {"manifestType": "schema", "wire": "v2", "filtered": True, "summary": False,
                   "defaults": {"verbose": False}, "skills": [material, physics, scene]}

        def read(reader, path):
            query = parse_qs(urlsplit(path).query)
            self.assertEqual(query, {"names": ["material:create,physics:material,scene:get_info"], "wire": ["v2"]})
            self.assertEqual(reader._session.headers["X-Expect-Instance"], "Editor_1")
            return self.response(payload)

        with mock.patch.object(self.sdk, "_get_with_retries", side_effect=read) as fetch:
            result = self.editor.signatures("material:create", "physics:material", "scene:get_info")
        fetch.assert_called_once()
        self.assertEqual(result["skills"], [material, physics, scene])
        self.assertEqual(result["status"], "success")

    def test_signature_query_keeps_bare_resource_and_duplicate_selector_semantics(self):
        component = {"name": "component", "sharedParams": {"name": {"type": "string"}},
                     "actions": {"get": {"outputs": ["value"]}, "set": {"required": ["value"]}}}
        payload = {"manifestType": "schema", "wire": "v2", "filtered": True, "summary": False,
                   "skills": [component]}
        with mock.patch.object(self.sdk, "_get_with_retries", return_value=self.response(payload)) as fetch:
            result = self.editor.signatures("component:get", "component", "component:set", "component:get")
        fetch.assert_called_once()
        query = parse_qs(urlsplit(fetch.call_args.args[1]).query)
        self.assertEqual(query["names"], ["component:get,component,component:set"])
        self.assertEqual(result["skills"], [component])

    def test_full_notes_signatures_keep_the_original_action_group_envelopes(self):
        component = {"manifestType": "schema", "wire": "v2", "filtered": True, "summary": False,
                    "skills": [{"name": "component", "actions": {"get": {}}}]}
        scene = {"manifestType": "schema", "wire": "v2", "filtered": True, "summary": False,
                 "skills": [{"name": "scene", "actions": {"save": {}}}]}

        def read(reader, path):
            query = parse_qs(urlsplit(path).query)
            self.assertEqual(query["names"], ["component"] if query["action"] == ["get"] else ["scene"])
            return self.response(component if query["action"] == ["get"] else scene)

        with mock.patch.object(self.sdk, "_get_with_retries", side_effect=read) as fetch:
            result = self.editor.signatures("component:get", "scene:save", full=True)
        self.assertEqual(fetch.call_count, 2)
        self.assertEqual(result, {"status": "success", "responses": [component, scene]})

    def test_server_selector_errors_are_reported_directly_without_hidden_retries(self):
        refusal = {"status": "error", "errorCode": "UNKNOWN_PARAM", "error": "Unsupported query parameter",
                   "details": {"parameter": "names"}}
        with mock.patch.object(self.sdk, "_get_with_retries", return_value=self.response(refusal, 400)) as fetch:
            result = self.editor.signatures("component:get", "scene:save")
        fetch.assert_called_once()
        self.assertEqual(result["status"], "error")
        self.assertEqual(result["errors"]["component:get"], refusal)
        self.assertEqual(result["errors"]["scene:save"], refusal)

    def test_business_errors_survive_http_success_without_retrying_wrong_instance(self):
        refusal = {"status": "error", "errorCode": "INSTANCE_MISMATCH", "error": "Wrong Editor"}
        with mock.patch.object(self.sdk, "_get_with_retries", return_value=self.response(refusal)) as fetch:
            result = self.editor.signatures("component:get")
        fetch.assert_called_once()
        self.assertEqual(result["errors"]["component:get"], refusal)

    def test_oversized_name_does_not_discard_other_raw_envelopes(self):
        too_long = "x" * 1800 + ":get"
        payload = {"manifestType": "schema", "wire": "v2", "filtered": True,
                   "skills": [{"name": "component", "actions": {"get": {}}}]}
        with mock.patch.object(self.sdk, "_get_with_retries", return_value=self.response(payload)) as fetch:
            result = self.editor.signatures("component:get", too_long, full=True)
        fetch.assert_called_once()
        self.assertEqual(result["status"], "partial")
        self.assertEqual(result["responses"], [payload])
        self.assertEqual(list(result["errors"]), [too_long])

    def test_resource_keeps_all_actions_when_later_chunk_is_scoped(self):
        def schema(actions):
            return self.response({"manifestType": "schema", "wire": "v2", "filtered": True,
                                  "skills": [{"name": "component", "actions": actions}]})

        with mock.patch.object(self.sdk, "_SIGNATURE_QUERY_LIMIT", 36), \
                mock.patch.object(self.sdk, "_get_with_retries",
                                  side_effect=[schema({"get": {}, "set": {}}), schema({"get": {}})]):
            result = self.editor.signatures("component", "component:get")
        self.assertEqual(result["status"], "success")
        self.assertEqual(set(result["skills"][0]["actions"]), {"get", "set"})

    def test_hidden_or_unknown_signatures_do_not_trigger_legacy_or_full_schema(self):
        payload = {"manifestType": "schema", "wire": "v2", "filtered": True,
                   "summary": False, "skills": []}
        with mock.patch.object(self.sdk, "_get_with_retries", return_value=self.response(payload)) as fetch:
            result = self.editor.signatures("component:hidden", "unknown:missing")
        fetch.assert_called_once()
        self.assertEqual(result["status"], "error")
        self.assertEqual(set(result["errors"]), {"component:hidden", "unknown:missing"})

    def test_long_signature_selector_lists_are_chunked_without_losing_order(self):
        selectors = [f"resource_{index:02d}_with_a_long_name:action_{index:02d}" for index in range(60)]

        def read(reader, path):
            names = parse_qs(urlsplit(path).query)["names"][0].split(",")
            skills = []
            for selector in names:
                resource, action = selector.split(":", 1)
                skills.append({"name": resource, "actions": {action: {"required": ["id"]}}})
            return self.response({"manifestType": "schema", "wire": "v2", "filtered": True,
                                  "summary": False, "skills": skills})

        with mock.patch.object(self.sdk, "_get_with_retries", side_effect=read) as fetch:
            result = self.editor.signatures(*selectors)
        self.assertGreater(fetch.call_count, 1)
        self.assertEqual([f"{skill['name']}:{next(iter(skill['actions']))}" for skill in result["skills"]], selectors)

    def test_query_chunking_counts_encoded_action_and_rejects_an_oversized_selector(self):
        selectors = [f"resource_{index:02d}_long_name:action_{index:02d}" for index in range(60)]
        chunks, errors = self.sdk._signature_query_chunks(selectors, notes=False, action="x" * 250)
        self.assertFalse(errors)
        self.assertGreater(len(chunks), 1)
        for chunk in chunks:
            query = {"names": ",".join(chunk), "wire": "v2", "action": "x" * 250, "notes": "0"}
            self.assertLessEqual(len(self.sdk.urlencode(query)), self.sdk._SIGNATURE_QUERY_LIMIT)
        too_long = "resource_" + ("x" * 1800) + ":action"
        chunks, errors = self.sdk._signature_query_chunks([too_long, "component:get"], notes=True)
        self.assertEqual(errors, [too_long])
        self.assertEqual(chunks, [["component:get"]])

    def test_batch_wire_summary_and_dry_run_token_are_explicit_opt_ins(self):
        ok = self.response({"status": "dryRun", "valid": True, "dryRunToken": "token"})
        steps = [{"skill": "scene", "args": {"action": "save"}}]
        with mock.patch.object(self.editor._session, "post", return_value=ok) as post:
            self.editor.execute_batch(steps, dry_run=True, dry_run_token="token", wire="v2", summary=True)
        url = urlsplit(post.call_args.args[0])
        self.assertEqual(parse_qs(url.query), {"mode": ["dryRun"], "dryRunToken": ["token"],
                                               "wire": ["v2"], "summary": ["1"]})
        self.assertEqual(json.loads(post.call_args.kwargs["data"]), {"steps": steps})

    def test_batch_keeps_v1_default_and_does_not_add_summary_query(self):
        with mock.patch.object(self.editor._session, "post", return_value=self.response({"status": "completed"})) as post:
            self.editor.execute_batch([], dry_run=True)
        url = urlsplit(post.call_args.args[0])
        self.assertEqual(parse_qs(url.query), {"mode": ["dryRun"]})

    def test_batch_dry_run_required_retry_keeps_wire_and_summary_and_uses_fresh_token(self):
        refusal = {"status": "error", "errorCode": "DRYRUN_REQUIRED",
                   "details": {"dryRunToken": "fresh-token"}}
        accepted = {"status": "completed", "executed": 1}
        body = self.response(refusal, 403)
        result = self.response(accepted)
        steps = [{"skill": "scene", "args": {"action": "save"}}]
        with mock.patch.object(self.editor._session, "post", side_effect=[body, result]) as post:
            self.assertEqual(self.editor.execute_batch(steps, retry_dry_run_required=True,
                                                       wire="v2", summary=True), accepted)
        self.assertEqual(parse_qs(urlsplit(post.call_args_list[0].args[0]).query), {"wire": ["v2"], "summary": ["1"]})
        self.assertEqual(parse_qs(urlsplit(post.call_args_list[1].args[0]).query),
                         {"wire": ["v2"], "summary": ["1"], "dryRunToken": ["fresh-token"]})
        self.assertEqual([json.loads(call.kwargs["data"]) for call in post.call_args_list],
                         [{"steps": steps}, {"steps": steps}])

    def test_module_batch_wrapper_exposes_wire_and_summary_options(self):
        proxy = mock.Mock()
        with mock.patch.object(self.sdk, "_default_client", proxy):
            self.sdk.execute_batch([], wire="v2", summary=True)
        proxy.execute_batch.assert_called_once_with([], dry_run=False, continue_on_error=None, diff=False,
                                                    mode=None, dry_run_token=None,
                                                    retry_dry_run_required=False, wire="v2", summary=True)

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

    def test_job_summary_only_changes_wait_reads_for_both_receipt_shapes(self):
        receipts = [{"status": "success", "result": {"jobId": "j"}},
                    {"status": "running", "jobId": "j"}]
        with mock.patch.object(self.editor._session, "post", side_effect=[
                self.response(receipt) for receipt in receipts]) as post, \
                mock.patch.object(self.editor, "wait_for_job", return_value={"status": "completed"}) as wait, \
                mock.patch.object(self.sdk, "_default_client", self.editor):
            self.editor.call("test:discover", wait_for_job=True, job_timeout=7)
            wait.assert_called_once_with("j", timeout=7)
            result = self.sdk.call_skill("test:discover", wait_for_job=True, job_timeout=7, job_summary=True)
            self.assertEqual(result, {"status": "completed"})
            wait.assert_called_with("j", timeout=7, summary=True)
        self.assertEqual(post.call_count, 2)
        self.assertEqual(post.call_args_list[0], post.call_args_list[1])
        self.assertEqual(json.loads(post.call_args.kwargs["data"]), {"action": "discover", "verbose": False})

    def test_job_summary_keeps_receipts_when_not_waiting_and_never_waits_on_errors(self):
        receipt = {"status": "success", "result": {"jobId": "j"}}
        rejected = {"status": "error", "jobId": "j", "errorCode": "MODE_RESTRICTED", "error": "Denied"}
        with mock.patch.object(self.editor._session, "post", side_effect=[
                self.response(receipt), self.response(receipt), self.response(rejected)]) as post, \
                mock.patch.object(self.editor, "wait_for_job") as wait:
            self.assertEqual(self.editor.call("test:discover", job_summary=True),
                             {"success": True, "jobId": "j"})
            self.assertEqual(self.editor.call("test:discover", job_summary=True, wait_for_job=True,
                                              _raw_response=True), receipt)
            result = self.editor.call("test:discover", job_summary=True, wait_for_job=True)
            self.assertEqual(result["errorCode"], "MODE_RESTRICTED")
            self.assertFalse(result["success"])
        wait.assert_not_called()
        self.assertEqual(post.call_count, 3)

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
