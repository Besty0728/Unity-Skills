"""Offline unit tests for the Antigravity (`agy`) eval host adapter.

Covers CLI model aliases, command building, environment hygiene, multi-layer host isolation,
empirically verified stream-json token semantics (launch-wide and (t0, t1] attempt windows),
tool/error/suspicious-path parsing, timeout process-group cleanup, and end-to-end suite3 runs
against the in-process usk_eval runner and fake editor.
"""
import argparse
import datetime
import json
import os
from pathlib import Path
import shlex
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)                      # eval/tests: runner/, e2e/
sys.path.insert(0, os.path.dirname(HERE))     # eval: harness/, cli, suite3

from runner.runner_support import Bench, store  # noqa: E402
from e2e.e2e_pack import E2EPack  # noqa: E402
from harness import classify as C  # noqa: E402
from harness import env as E  # noqa: E402
from harness import metrics as M  # noqa: E402
from harness import solver_driver as D  # noqa: E402
from harness import subject as S  # noqa: E402
from usk_eval import session as runner_session  # noqa: E402
from usk_eval import usage as runner_usage  # noqa: E402
import cli  # noqa: E402
import suite3  # noqa: E402

NEON_MED = "gemini-4-neon-medium"
NEON_LOW = "gemini-4-neon-low"


def iso(epoch):
    return store.iso(datetime.datetime.fromtimestamp(epoch, datetime.timezone.utc))


def write_stamped(out_dir, events):
    stream = os.path.join(out_dir, "subject.stream.jsonl")
    stamps = os.path.join(out_dir, "subject.stream.times")
    with open(stream, "w", encoding="utf-8") as handle:
        handle.write("".join(json.dumps(event) + "\n" for _t, event in events))
    with open(stamps, "w", encoding="utf-8") as handle:
        handle.write("".join("%.6f\n" % t for t, _event in events))
    return {"stream": stream, "stamps": stamps}


def agy_init(model=NEON_MED, cid="conv-agy-1", cwd="/tmp/eve-s/abc"):
    return {
        "event": "init",
        "conversation_id": cid,
        "init": {
            "model": model,
            "cwd": cwd,
            "tools": ["read_file", "run_command", "write_to_file"],
            "permission_mode": "always-proceed",
        },
    }


def agy_agent_step(step_index, inp, out, think=0, cache_read=0, cache_write=0, cid="conv-agy-1",
                   state="DONE", step_type="agent_response"):
    usage = {
        "input_tokens": inp,
        "output_tokens": out,
        "thinking_tokens": think,
        "cache_read_tokens": cache_read,
        "total_tokens": inp + out,
    }
    if cache_write:
        usage["cache_creation_tokens"] = cache_write
    return {
        "event": "step_update",
        "step_update": {
            "conversation_id": cid,
            "step_index": step_index,
            "state": state,
            "step_type": step_type,
            "duration_seconds": 1.2,
            "usage": usage,
        },
    }


def agy_tool_step(step_index, tool_name, parameters, output=None, error=None, state="DONE", cid="conv-agy-1"):
    info = {"name": tool_name, "parameters": parameters}
    if output is not None:
        info["output"] = output
    if error is not None:
        info["error"] = error
    return {
        "event": "step_update",
        "step_update": {
            "conversation_id": cid,
            "step_index": step_index,
            "state": state,
            "step_type": "tool",
            "tool_name": tool_name,
            "tool_info": info,
        },
    }


def agy_result(inp, out, think=0, cache_read=0, cache_write=0, status="SUCCESS", response="done\n",
               error=None, cid="conv-agy-1", num_turns=1):
    usage = {
        "input_tokens": inp,
        "output_tokens": out,
        "thinking_tokens": think,
        "cache_read_tokens": cache_read,
        "total_tokens": inp + out,
    }
    if cache_write:
        usage["cache_creation_tokens"] = cache_write
    payload = {
        "conversation_id": cid,
        "status": status,
        "response": response,
        "duration_seconds": 4.5,
        "num_turns": num_turns,
        "usage": usage,
    }
    if error is not None:
        payload["error"] = error
    return {"event": "result", "result": payload}


class AgyCommandAndEnvTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.docs = self.temp.name
        Path(self.docs, "SKILL.md").write_text("Frozen protocol.\n", encoding="utf-8")

    def test_model_aliases_and_direct_ids(self):
        expected = {
            "neon-low": "gemini-4-neon-low",
            "neon-medium": "gemini-4-neon-medium",
            "neon-high": "gemini-4-neon-high",
            "neon-xhigh": "gemini-4-neon-xhigh",
        }
        for alias, full_id in expected.items():
            self.assertEqual(cli.MODELS[alias], full_id)
            self.assertEqual(cli._model_id(alias), full_id)
            self.assertEqual(cli._model_id(full_id), full_id)
        self.assertEqual(cli._effort("neon-low"), "low")
        self.assertEqual(cli._effort("neon-medium"), "medium")
        self.assertEqual(cli._effort("neon-high"), "high")
        self.assertEqual(cli._effort("neon-xhigh"), "xhigh")
        self.assertEqual(cli._effort("gemini-4-neon-medium"), "medium")

        cfgs = suite3.configs("agy", ["neon-medium", "gemini-4-neon-high", "gemini-4-carbon-low"], None, cli.MODELS)
        self.assertEqual([(c.host, c.alias, c.model, c.effort) for c in cfgs], [
            ("agy", "neon-medium", "gemini-4-neon-medium", "default"),
            ("agy", "gemini-4-neon-high", "gemini-4-neon-high", "default"),
            ("agy", "gemini-4-carbon-low", "gemini-4-carbon-low", "default"),
        ])
        self.assertEqual(suite3.DEFAULT_MODELS["agy"], ("neon-low", "neon-medium", "neon-high", "neon-xhigh"))
        self.assertEqual(suite3.DECLARED_HOSTS["agy"], "other")

    def test_build_command_flags_prompt_position_and_effort(self):
        cmd = S.build_command("TASK PROMPT", NEON_MED, "default", self.docs, 5.0, True, host="agy")
        self.assertEqual(cmd[0], "agy")
        self.assertIn("--output-format", cmd)
        self.assertEqual(cmd[cmd.index("--output-format") + 1], "stream-json")
        self.assertIn("--disable-slash-commands", cmd)
        self.assertIn("--dangerously-skip-permissions", cmd)
        self.assertEqual(cmd[cmd.index("--add-dir") + 1], self.docs)
        self.assertEqual(cmd[cmd.index("--model") + 1], NEON_MED)
        self.assertNotIn("--effort", cmd)
        self.assertNotIn("--max-budget-usd", cmd)
        # -p must immediately precede the prompt so agy does not consume a flag as the prompt.
        self.assertEqual(cmd[-2:], ["-p", "TASK PROMPT"])

        with_effort = S.build_command("TASK PROMPT", NEON_MED, "medium", self.docs, 5.0, False, host="agy")
        self.assertEqual(with_effort[with_effort.index("--effort") + 1], "medium")

        cfg_default = suite3.configs("agy", ["neon-medium"], None, cli.MODELS)[0]
        self.assertNotIn("--effort", suite3.build_command("TASK PROMPT", cfg_default, self.docs, 5.0, True))
        cfg_explicit = suite3.configs("agy", ["neon-medium"], "medium", cli.MODELS)[0]
        self.assertIn("--effort", suite3.build_command("TASK PROMPT", cfg_explicit, self.docs, 5.0, True))

        redacted = S.redact(cmd, "TASK PROMPT")
        self.assertEqual(redacted[-2:], ["-p", "<prompt>"])
        self.assertNotIn("TASK PROMPT", " ".join(redacted))

    def test_child_env_strips_session_vars_and_masks_secrets(self):
        injected = {
            "PATH": os.environ.get("PATH", ""),
            "ANTIGRAVITY_CONVERSATION_ID": "conv-parent",
            "ANTIGRAVITY_PROJECT_ID": "proj-parent",
            "ANTIGRAVITY_LS_ADDRESS": "localhost:59527",
            "ANTIGRAVITY_CSRF_TOKEN": "csrf-secret",
            "AGY_PRISM_PLUGIN_DATA": "/tmp/prism",
            "AGY_BROWSER_ACTIVE_PORT_FILE": "/tmp/port",
            "AGY_ACCOUNT": "work",
            "AGY_ADC_AUTH": "true",
            "CLAUDE_CODE_SESSION_ID": "claude-parent",
            "CODEX_THREAD_ID": "codex-parent",
            "GEMINI_API_KEY": "secret-gemini-key",
            "GOOGLE_CLOUD_LOCATION": "global",
        }
        with mock.patch.dict(os.environ, injected, clear=True):
            env = S.child_env("agy")
            for dropped in ("ANTIGRAVITY_CONVERSATION_ID", "ANTIGRAVITY_PROJECT_ID", "ANTIGRAVITY_LS_ADDRESS",
                            "ANTIGRAVITY_CSRF_TOKEN", "AGY_PRISM_PLUGIN_DATA", "AGY_BROWSER_ACTIVE_PORT_FILE",
                            "AGY_ACCOUNT", "CLAUDE_CODE_SESSION_ID", "CODEX_THREAD_ID"):
                self.assertNotIn(dropped, env)
            self.assertEqual(env["AGY_ADC_AUTH"], "true")
            self.assertEqual(env["GEMINI_API_KEY"], "secret-gemini-key")
            rec = S.env_record("agy")
            self.assertEqual(rec["GEMINI_API_KEY"], "<set>")
            self.assertEqual(rec["AGY_ADC_AUTH"], "true")
            self.assertEqual(rec["GOOGLE_CLOUD_LOCATION"], "global")

    def test_env_snapshot_records_agy_version(self):
        client = mock.Mock()
        client.health.return_value = {"version": "3.5.0", "unityVersion": "6000.0"}
        client.read.side_effect = [
            {"productName": "Eval", "platform": "OSXEditor"},
            {"pipelineType": "URP", "pipelineName": "URP", "defaultShader": "Lit", "colorProperty": "_BaseColor"},
        ]
        with mock.patch.object(E, "plugin_lock", return_value={"version": "3.5.0", "hash": "abc"}), \
             mock.patch.object(E, "_version", side_effect=lambda cmd: "ver:" + os.path.basename(cmd[0])):
            snap = E.snapshot(client, "/project", include_tools=True)
        self.assertEqual(snap["tools"]["agy"], "ver:agy")

    def test_cli_accepts_host_agy_across_subcommands(self):
        for argv in (
            ["run", "--task", "S01", "--model", "neon-medium", "--host", "agy"],
            ["suite", "--plan", "pilot", "--host", "agy", "--dry-run"],
            ["suite3", "--suite", "agy-test", "--host", "agy", "--models", "gemini-4-neon-medium", "--dry-run"],
        ):
            with self.subTest(argv=argv), \
                 mock.patch.object(cli, "cmd_run", return_value=0), \
                 mock.patch.object(cli, "cmd_suite", return_value=0), \
                 mock.patch.object(cli, "cmd_suite3", return_value=0):
                self.assertEqual(cli.main(argv), 0)


class AgyIsolationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        root = Path(self.temp.name)
        self.home = root / "home"
        self.sandbox = root / "sandbox"
        self.docs = root / "docs"
        self.out = root / "out"
        for folder in (self.home, self.sandbox, self.docs, self.out):
            folder.mkdir(parents=True)
        (self.docs / "SKILL.md").write_text("\ufeff---\nname: unity-skills\n---\nFrozen protocol body.\n",
                                            encoding="utf-8")
        # Populate global host directories mimicking a real developer workstation.
        self._write(self.home / ".gemini" / "config" / "skills" / "unity-skills" / "SKILL.md",
                    "---\nname: unity-skills\n---\nHOST COPY DO NOT LOAD\n")
        self._write(self.home / ".gemini" / "config" / "skills" / "unity-skills-eval" / "SKILL.md",
                    "---\nname: unity-skills-eval\n---\nHOST EVAL\n")
        self._write(self.home / ".gemini" / "antigravity" / "skills" / "legacy-unity" / "SKILL.md",
                    "---\nname: legacy-alias\n---\nLEGACY\n")
        self._write(self.home / ".agents" / "skills" / "eval" / "SKILL.md", "---\nname: eval\n---\n")
        (self.home / ".gemini" / "config" / "plugins" / "agy-fast").mkdir(parents=True)
        (self.home / ".gemini" / "config" / "plugins" / "gemini-api").mkdir(parents=True)
        self._write(self.home / ".gemini" / "config" / "rules" / "personal.md", "Personal rule\n")
        self._write(self.home / ".gemini" / "config" / "agents" / "helper.md", "Helper agent\n")
        # Unrelated CLI-priority skill is recorded and denied by permissions.deny without blocking runs.
        self._write(self.home / ".gemini" / "antigravity-cli" / "skills" / "ego-browser" / "SKILL.md",
                    "---\nname: ego-browser\n---\n")
        # Empty global mcp_config.json is safe.
        self._write(self.home / ".gemini" / "config" / "mcp_config.json", "")

    @staticmethod
    def _write(path, text):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def _mock_plugins(self, plugins=None):
        payload = [{"name": "agy-fast", "enabled": True, "path": str(self.home / ".gemini/config/plugins/agy-fast")},
                   {"name": "extra-plugin", "enabled": True, "path": "/opt/plugins/extra-dir"}] if plugins is None else plugins
        return subprocess.CompletedProcess([], 0, json.dumps(payload), "")

    def test_isolation_excludes_all_host_surfaces_and_injects_warm_skill_identically(self):
        with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins()):
            extra, harness_files = S._agy_isolation(str(self.sandbox), str(self.docs), True,
                                                    {"HOME": str(self.home)}, str(self.out),
                                                    home_dir=str(self.home))

        self.assertEqual(extra[0], "--settings")
        settings = json.loads(extra[1])
        self.assertTrue(settings["disableSlashCommands"])
        self.assertIn("mcp(*)", settings["permissions"]["deny"])
        self.assertIn("read_file(%s)" % (self.home / ".gemini/config/skills"), settings["permissions"]["deny"])
        self.assertIn("read_file(%s)" % (self.home / ".gemini/config/plugins"), settings["permissions"]["deny"])
        self.assertIn("read_file(%s)" % (self.home / ".agents/skills"), settings["permissions"]["deny"])

        skills_manifest = json.loads((self.sandbox / ".agents" / "skills.json").read_text(encoding="utf-8"))
        for expected in ("unity-skills", "unity-skills-eval", "legacy-unity", "legacy-alias", "eval"):
            self.assertIn(expected, skills_manifest["exclude"])

        plugins_manifest = json.loads((self.sandbox / ".agents" / "plugins.json").read_text(encoding="utf-8"))
        for expected in ("agy-fast", "gemini-api", "extra-plugin", "extra-dir"):
            self.assertIn(expected, plugins_manifest["exclude"])

        rules_manifest = json.loads((self.sandbox / ".agents" / "rules.json").read_text(encoding="utf-8"))
        self.assertIn("personal.md", rules_manifest["exclude"])
        self.assertIn("personal", rules_manifest["exclude"])

        # Warm injection writes exact WARM_PREFACE + BOM-stripped frozen SKILL.md into sandbox AGENTS.md.
        warm_text = (self.sandbox / "AGENTS.md").read_text(encoding="utf-8")
        self.assertEqual(warm_text, S.WARM_PREFACE + "---\nname: unity-skills\n---\nFrozen protocol body.\n")

        evidence = json.loads((self.out / "subject.isolation.json").read_text(encoding="utf-8"))
        self.assertTrue(evidence["verified"])
        self.assertTrue(evidence["warmInjected"])
        self.assertEqual(evidence["warmFile"], "AGENTS.md")
        self.assertEqual(evidence["warmBytes"], len(warm_text.encode("utf-8")))
        self.assertEqual([s["name"] for s in evidence["unexcludableCliSkills"]], ["ego-browser"])

        # Agent output survives while harness isolation files are cleaned before _collect_outputs.
        (self.sandbox / "final.json").write_text('{"ok": true}', encoding="utf-8")
        S._cleanup_agy_sandbox(str(self.sandbox), harness_files)
        self.assertFalse((self.sandbox / "AGENTS.md").exists())
        self.assertFalse((self.sandbox / ".agents").exists())
        self.assertTrue((self.sandbox / "final.json").exists())

    def test_warm_injection_tracks_distinct_frozen_docs_identically(self):
        # Verify v3.0.4 and Round 4 frozen SKILL.md docs are injected through the exact same mechanism
        # with accurate byte counts and distinct SHA-256 digests in subject.isolation.json.
        shas = []
        for label, body in (("v304", "# UnitySkills v3.0.4\nLegacy rules.\n"),
                            ("round4", "# UnitySkills Round 4\nZero-discovery batch rules.\n")):
            docs = self.docs.parent / ("docs-" + label)
            sandbox = self.sandbox.parent / ("sb-" + label)
            out = self.out.parent / ("out-" + label)
            for p in (docs, sandbox, out):
                p.mkdir()
            (docs / "SKILL.md").write_text(body, encoding="utf-8")
            with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins([])):
                _extra, hf = S._agy_isolation(str(sandbox), str(docs), True,
                                              {"HOME": str(self.home)}, str(out), home_dir=str(self.home))
            expected = S.WARM_PREFACE + body
            self.assertEqual((sandbox / "AGENTS.md").read_text(encoding="utf-8"), expected)
            ev = json.loads((out / "subject.isolation.json").read_text(encoding="utf-8"))
            self.assertEqual(ev["warmBytes"], len(expected.encode("utf-8")))
            shas.append(ev["warmSha256"])
            S._cleanup_agy_sandbox(str(sandbox), hf)
        self.assertNotEqual(shas[0], shas[1])

    def test_cold_mode_writes_no_agents_md(self):
        with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins([])):
            _extra, harness_files = S._agy_isolation(str(self.sandbox), str(self.docs), False,
                                                     {"HOME": str(self.home)}, str(self.out),
                                                     home_dir=str(self.home))
        self.assertFalse((self.sandbox / "AGENTS.md").exists())
        evidence = json.loads((self.out / "subject.isolation.json").read_text(encoding="utf-8"))
        self.assertTrue(evidence["verified"])
        self.assertFalse(evidence["warmInjected"])
        S._cleanup_agy_sandbox(str(self.sandbox), harness_files)

    def test_conflicting_unexcludable_cli_skill_fails_closed(self):
        self._write(self.home / ".gemini" / "antigravity-cli" / "skills" / "unity-skills" / "SKILL.md",
                    "---\nname: unity-skills\n---\n")
        with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins([])):
            with self.assertRaisesRegex(ValueError, "un-excludable CLI skill conflicts"):
                S._agy_isolation(str(self.sandbox), str(self.docs), True,
                                 {"HOME": str(self.home)}, str(self.out), home_dir=str(self.home))
        evidence = json.loads((self.out / "subject.isolation.json").read_text(encoding="utf-8"))
        self.assertFalse(evidence["verified"])
        self.assertTrue(evidence["conflictingCliSkills"])

    def test_global_root_rules_and_enabled_mcp_fail_closed(self):
        self._write(self.home / ".gemini" / "AGENTS.md", "Global host rule")
        with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins([])):
            with self.assertRaisesRegex(ValueError, "personal global rule file"):
                S._agy_isolation(str(self.sandbox), str(self.docs), False,
                                 {"HOME": str(self.home)}, str(self.out), home_dir=str(self.home))
        (self.home / ".gemini" / "AGENTS.md").unlink()

        # Disabled global MCP server passes; enabled global MCP server fails closed.
        self._write(self.home / ".gemini" / "config" / "mcp_config.json",
                    json.dumps({"mcpServers": {"off": {"command": "x", "disabled": True}}}))
        with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins([])):
            _extra, hf = S._agy_isolation(str(self.sandbox), str(self.docs), False,
                                          {"HOME": str(self.home)}, str(self.out), home_dir=str(self.home))
            S._cleanup_agy_sandbox(str(self.sandbox), hf)

        self._write(self.home / ".gemini" / "config" / "mcp_config.json",
                    json.dumps({"mcpServers": {"active_srv": {"command": "x"}}}))
        with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins([])):
            with self.assertRaisesRegex(ValueError, "enabled global MCP servers"):
                S._agy_isolation(str(self.sandbox), str(self.docs), False,
                                 {"HOME": str(self.home)}, str(self.out), home_dir=str(self.home))

    def test_oversized_warm_skill_and_plugin_inventory_error_fail_closed(self):
        (self.docs / "SKILL.md").write_text("x" * (S.AGY_MAX_RULE_BYTES + 100), encoding="utf-8")
        with mock.patch.object(S.subprocess, "run", return_value=self._mock_plugins([])):
            with self.assertRaisesRegex(ValueError, "exceeds 24000-byte rule limit"):
                S._agy_isolation(str(self.sandbox), str(self.docs), True,
                                 {"HOME": str(self.home)}, str(self.out), home_dir=str(self.home))
        with mock.patch.object(S.subprocess, "run",
                               return_value=subprocess.CompletedProcess([], 1, "", "boom")):
            with self.assertRaisesRegex(ValueError, "plugin inventory failed"):
                S._agy_isolation(str(self.sandbox), str(self.docs), False,
                                 {"HOME": str(self.home)}, str(self.out), home_dir=str(self.home))


class AgyMetricsTests(unittest.TestCase):
    def parse(self, events, host="agy"):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp, "subject.stream.jsonl")
            path.write_text("\n".join(json.dumps(e) for e in events) + "\n", encoding="utf-8")
            return M.parse(str(path), 8091, is_read_only=lambda s: s.endswith("_find"), host=host)

    def test_empirically_verified_token_math_tools_http_and_errors(self):
        # Mirrors the exact stream shape observed empirically from agy 1.5.29.
        events = [
            agy_init(NEON_LOW),
            agy_agent_step(2, inp=16428, out=230, think=121, cache_read=0),
            agy_tool_step(3, "read_file", {"Path": "/tmp/eve-d/abc/docs/SKILL.md"}, state="ACTIVE"),
            agy_tool_step(3, "read_file", {"Path": "/tmp/eve-d/abc/docs/SKILL.md"},
                          output="100 lines, 5000 bytes", state="DONE"),
            agy_tool_step(4, "run_command", {"CommandLine":
                          "curl http://localhost:8091/health && curl http://127.0.0.1:8090/skill/gameobject_find"},
                          state="ACTIVE"),
            agy_tool_step(4, "run_command", {"CommandLine":
                          "curl http://localhost:8091/health && curl http://127.0.0.1:8090/skill/gameobject_find"},
                          output='Command exited with code 0.\n{"errorCode":"TARGET_NOT_FOUND"}', state="DONE"),
            agy_tool_step(5, "run_command", {"CommandLine": "false"},
                          output="Command exited with code 1.\n\nNo output from the command.", state="DONE"),
            agy_tool_step(6, "read_file", {"Path": "/tmp/nope"},
                          error={"type": "TOOL_ERROR", "message": "not found"}, state="ERROR"),
            agy_agent_step(7, inp=2651, out=164, think=75, cache_read=14079),
            agy_agent_step(8, inp=100, out=10, think=0, cache_read=0, step_type="checkpoint"),
            agy_result(inp=19179, out=404, think=196, cache_read=14079),
        ]
        # Verify both explicit host="agy" and auto-detection with host=None.
        for host_arg in ("agy", None):
            row = self.parse(events, host=host_arg)
            self.assertEqual(row["host"], "agy")
            self.assertEqual(row["identitySource"], "init.model")
            self.assertTrue(M.model_matches(NEON_LOW, row))
            self.assertFalse(M.model_matches(NEON_MED, row))
            self.assertEqual(row["assistantMessages"], 2)
            self.assertEqual(row["toolCounts"], {"read_file": 2, "run_command": 2})
            self.assertEqual(row["httpTotal"], 2)
            self.assertEqual(row["httpByKind"], {"health": 1, "exec_read": 1})
            self.assertEqual(row["foreignPorts"], [8090])
            self.assertEqual(row["errorCodes"], {"TARGET_NOT_FOUND": 1})
            self.assertEqual(row["toolErrors"], 2)  # run_command exit code 1 + read_file ERROR
            self.assertEqual(row["evidenceProblems"], [])

            tok = row["tokens"]
            self.assertEqual(tok["source"], "result.usage")
            self.assertEqual(tok["input"], 19179)          # exclusive of cache_read_tokens
            self.assertEqual(tok["cacheRead"], 14079)
            self.assertEqual(tok["cacheWrite"], 0)
            self.assertEqual(tok["output"], 404)           # inclusive of thinking_tokens
            self.assertEqual(tok["reasoning"], 196)
            self.assertEqual(tok["reasoningOutput"], 196)
            self.assertEqual(tok["processed"], 19179 + 404 + 14079)
            self.assertEqual(tok["uncached"], 19179 + 404)
            self.assertNotIn("stepUsageMismatch", tok)
            self.assertIn(NEON_LOW, tok["byModel"])

    def test_suspicious_paths_flag_all_host_skill_and_plugin_roots(self):
        paths = (
            "/Users/betsy/.gemini/config/skills/unity-skills/SKILL.md",
            "/Users/betsy/.gemini/antigravity/skills/old/SKILL.md",
            "/Users/betsy/.gemini/antigravity-cli/skills/ego-browser/SKILL.md",
            "/Users/betsy/.gemini/skills/shared/SKILL.md",
            "/Users/betsy/.gemini/config/plugins/agy-fast/rules/AGENTS.md",
            "/Users/betsy/.agents/skills/eval/SKILL.md",
        )
        for idx, path in enumerate(paths):
            with self.subTest(path=path):
                row = self.parse([
                    agy_init(),
                    agy_tool_step(idx + 1, "read_file", {"Path": path}, state="ACTIVE"),
                    agy_tool_step(idx + 1, "read_file", {"Path": path}, state="ERROR",
                                  error={"type": "TOOL_ERROR", "message": "denied"}),
                    agy_result(10, 5),
                ])
                # Deduplicated across ACTIVE + ERROR for the same step_index.
                self.assertEqual(len(row["suspiciousAccess"]), 1)
                self.assertEqual(row["suspiciousAccess"][0]["tool"], "read_file")

    def test_timeout_recovers_step_usage_and_error_result_invalidates(self):
        # Timed out before result event: tokens recover from step_update.usage.
        row = self.parse([
            agy_init(NEON_MED),
            agy_agent_step(1, inp=500, out=100, think=40, cache_read=1000),
            agy_agent_step(2, inp=200, out=50, think=20, cache_read=1500),
        ])
        self.assertEqual(row["tokens"]["source"], "step_update.usage")
        self.assertEqual(row["tokens"]["input"], 700)
        self.assertEqual(row["tokens"]["output"], 150)
        self.assertEqual(row["tokens"]["cacheRead"], 2500)
        self.assertEqual(row["tokens"]["reasoning"], 60)
        self.assertEqual(row["tokens"]["processed"], 3350)
        self.assertEqual(row["evidenceProblems"], [])

        # Error result without init fails identity and sets host_api_error.
        err_row = self.parse([agy_result(0, 0, status="ERROR", response="", error="invalid model selection")])
        self.assertFalse(M.model_matches(NEON_MED, err_row))
        self.assertTrue(err_row["result"]["is_error"])
        self.assertIn("invalid model selection", err_row["result"]["api_error_status"])
        self.assertIn("provider_model_identity_unavailable", err_row["evidenceProblems"])

        # Error result with valid init invalidates via host_api_error in classify.
        err_with_init = self.parse([agy_init(NEON_MED),
                                    agy_result(100, 10, status="ERROR", response="", error="upstream HTTP 503")])
        card = mock.Mock(strict=True, score=1.0)
        status, reasons = C.classify(card, subject={"model": NEON_MED, "timedOut": False, "returncode": 1},
                                     metrics=err_with_init, model_ok=M.model_matches(NEON_MED, err_with_init))
        self.assertEqual(status, "invalid")
        self.assertTrue(reasons[0].startswith("host_api_error:"))

        # Divergent step_update sum vs result.usage is recorded as stepUsageMismatch.
        diverged = self.parse([
            agy_init(NEON_MED),
            agy_agent_step(1, inp=100, out=20, think=5, cache_read=50),
            agy_result(inp=110, out=20, think=5, cache_read=50),
        ])
        self.assertEqual(diverged["tokens"]["stepUsageMismatch"], {"input_tokens": 10})


class AgySuite3UsageAndVerdictTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir, True)

    def test_attempt_window_and_launch_wide_usage_and_runner_batch_usage_compat(self):
        t = 1800000000.0
        events = [
            (t, agy_init(NEON_MED, cid="conv-win-1")),
            (t + 1, agy_agent_step(1, inp=500, out=50, think=20, cache_read=0, cid="conv-win-1")),         # before t0
            (t + 10, agy_agent_step(2, inp=100, out=10, think=5, cache_read=200, cid="conv-win-1")),      # == t0 (excluded)
            (t + 11, agy_agent_step(3, inp=1000, out=100, think=60, cache_read=4000, cid="conv-win-1",
                                    state="ACTIVE")),
            (t + 12, agy_agent_step(3, inp=1000, out=120, think=70, cache_read=4000, cid="conv-win-1",
                                    state="DONE")),                                                        # overwrites step 3
            (t + 15, agy_agent_step(4, inp=300, out=30, think=0, cache_read=5000, cache_write=50,
                                    cid="conv-win-1", step_type="checkpoint")),
            (t + 20, agy_agent_step(5, inp=200, out=20, think=10, cache_read=5200, cid="conv-win-1")),    # == t1 (included)
            (t + 25, agy_agent_step(6, inp=99, out=9, think=0, cache_read=0, cid="conv-win-1")),          # after t1
            (t + 26, agy_result(inp=2199, out=229, think=105, cache_read=14400, cache_write=50, cid="conv-win-1")),
        ]
        run = dict(write_stamped(self.dir, events), host="agy")

        win = suite3.host_usage(run, iso(t + 10), iso(t + 20))
        self.assertEqual(win["source"], "stream")
        self.assertEqual(win["sessionIds"], ["conv-win-1"])
        self.assertEqual(win["models"], [NEON_MED])
        self.assertEqual(win["messages"], 3)
        self.assertEqual(win["tokens"], {
            "input": 1500,
            "output": 170,
            "cacheRead": 14200,
            "cacheWrite": 50,
            "reasoning": 80,
            "processed": 1500 + 170 + 14200 + 50,
        })
        self.assertIsNone(suite3.host_usage(run, iso(t + 30), iso(t + 40)))
        self.assertIsNone(suite3.host_usage(run, None, iso(t + 20)))
        self.assertEqual(suite3.stream_ids(run), "conv-win-1")

        # Launch-wide usage matches result.usage.
        launch = suite3.agy_launch_usage(run)
        self.assertEqual(launch["tokens"]["input"], 2199)
        self.assertEqual(launch["tokens"]["output"], 229)
        self.assertEqual(launch["tokens"]["cacheRead"], 14400)
        self.assertEqual(launch["tokens"]["cacheWrite"], 50)
        self.assertEqual(launch["tokens"]["reasoning"], 105)
        self.assertEqual(launch["tokens"]["processed"], 2199 + 229 + 14400 + 50)

        # Compatibility check against the real usk_eval runner batch_usage() validator.
        rec_path = os.path.join(self.dir, "usage.json")
        with open(rec_path, "w", encoding="utf-8") as handle:
            json.dump(win, handle)
        parsed = runner_session.batch_usage(runner_usage, rec_path,
                                            {"issuedAt": iso(t + 10), "submittedAt": iso(t + 20)})
        self.assertEqual(parsed["source"], "stream")
        self.assertEqual(parsed["tokens"]["processed"], win["tokens"]["processed"])
        self.assertEqual(parsed["tokens"]["reasoning"], 80)
        self.assertEqual(parsed["model"], {"values": [NEON_MED], "source": "provider-returned"})

    def test_host_verdict_contaminates_forbidden_and_gemini_paths_and_flags_isolation_failure(self):
        def make_run(events, **extra):
            t = time.time()
            run = dict(write_stamped(self.dir, [(t + i, e) for i, e in enumerate(events)]),
                       host="agy", model=NEON_MED, returncode=0, timedOut=False, isolationVerified=True,
                       processCleanup={"attempted": False, "ok": True, "errors": []}, finalizationErrors=[])
            run.update(extra)
            return run

        clean = make_run([agy_init(NEON_MED), agy_agent_step(1, 10, 5), agy_result(10, 5)])
        self.assertEqual(suite3.host_verdict(clean, 8090)[:2], (None, []))

        for bad_cmd in (
            "cat /p/Library/UnitySkills/eval/current.json",
            "cat /p/Library/PackageCache/com.besty.unity-skills@1/Evaluation~/usk_eval/scope.py",
            "cat /Users/betsy/.gemini/config/skills/unity-skills/SKILL.md",
            "cat /Users/betsy/.gemini/config/plugins/agy-fast/rules/AGENTS.md",
            "cat /Users/betsy/.agents/skills/eval/SKILL.md",
        ):
            run = make_run([agy_init(NEON_MED), agy_tool_step(1, "run_command", {"CommandLine": bad_cmd}),
                            agy_result(10, 5)])
            status, reasons, _m = suite3.host_verdict(run, 8090)
            self.assertEqual(status, "contaminated", bad_cmd)
            self.assertIn("evaluation/user paths", reasons[0])

        unverified = make_run([], isolationVerified=False)
        status, reasons, _m = suite3.host_verdict(unverified, 8090)
        self.assertEqual(status, "invalid")
        self.assertEqual(reasons[0], "agy_isolation_unverified")


@unittest.skipIf(os.name != "posix", "process groups and shebang scripts")
class AgyFakeProcessTests(unittest.TestCase):
    """Real subprocess execution of launch_host and subject.run with a fake `agy` binary on PATH."""

    FAKE_AGY = r'''#!%s
import json, os, sys, time
if len(sys.argv) >= 3 and sys.argv[1] == "plugin" and sys.argv[2] == "list":
    print(json.dumps([{"name": "agy-fast", "enabled": True, "path": "/tmp/fake/agy-fast"}]), flush=True)
    sys.exit(0)
if len(sys.argv) >= 2 and sys.argv[1] == "--version":
    print("1.5.29", flush=True)
    sys.exit(0)
with open(os.environ["FAKE_META"], "w", encoding="utf-8") as handle:
    json.dump({
        "argv": sys.argv[1:],
        "cwd": os.getcwd(),
        "hasAgentsMd": os.path.isfile("AGENTS.md"),
        "agentsMd": open("AGENTS.md", encoding="utf-8").read() if os.path.isfile("AGENTS.md") else None,
        "skillsJson": json.load(open(".agents/skills.json", encoding="utf-8")) if os.path.isfile(".agents/skills.json") else None,
        "pluginsJson": json.load(open(".agents/plugins.json", encoding="utf-8")) if os.path.isfile(".agents/plugins.json") else None,
    }, handle)
model = sys.argv[sys.argv.index("--model") + 1]
print(json.dumps({"event": "init", "conversation_id": "conv-proc-1", "init": {"model": model, "cwd": os.getcwd(), "tools": ["run_command"], "permission_mode": "always-proceed"}}), flush=True)
time.sleep(0.05)
print(json.dumps({"event": "step_update", "step_update": {"conversation_id": "conv-proc-1", "step_index": 1, "state": "DONE", "step_type": "agent_response", "usage": {"input_tokens": 120, "output_tokens": 30, "thinking_tokens": 10, "cache_read_tokens": 80, "total_tokens": 150}}}), flush=True)
with open("final.json", "w", encoding="utf-8") as handle:
    json.dump({"ok": True}, handle)
if os.environ.get("FAKE_HANG"):
    time.sleep(60)
print(json.dumps({"event": "result", "result": {"conversation_id": "conv-proc-1", "status": "SUCCESS", "response": "ok\n", "duration_seconds": 0.1, "num_turns": 1, "usage": {"input_tokens": 120, "output_tokens": 30, "thinking_tokens": 10, "cache_read_tokens": 80, "total_tokens": 150}}}), flush=True)
'''

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.bin_dir = os.path.join(self.tmp, "bin")
        self.home_dir = os.path.join(self.tmp, "home")
        os.makedirs(self.bin_dir)
        os.makedirs(os.path.join(self.home_dir, ".gemini", "config", "skills", "unity-skills"))
        Path(self.home_dir, ".gemini/config/skills/unity-skills/SKILL.md").write_text("---\nname: unity-skills\n---\n",
                                                                                     encoding="utf-8")
        agy_bin = os.path.join(self.bin_dir, "agy")
        with open(agy_bin, "w", encoding="utf-8") as handle:
            handle.write(self.FAKE_AGY % sys.executable)
        os.chmod(agy_bin, 0o755)
        self.meta_path = os.path.join(self.tmp, "meta.json")
        self.environ = {
            "PATH": self.bin_dir + os.pathsep + os.environ.get("PATH", ""),
            "HOME": self.home_dir,
            "FAKE_META": self.meta_path,
        }
        self.docs = os.path.join(self.tmp, "docs")
        os.makedirs(self.docs)
        Path(self.docs, "SKILL.md").write_text("Frozen Round 4 SKILL.\n", encoding="utf-8")

    def test_launch_host_warm_isolation_stamping_and_cleanup(self):
        sandbox = os.path.join(self.tmp, "sandbox")
        out = os.path.join(self.tmp, "out")
        os.makedirs(sandbox)
        os.makedirs(out)
        config = suite3.configs("agy", ["neon-medium"], None, cli.MODELS)[0]
        self.assertEqual(suite3.host_version("agy", self.environ), "1.5.29")

        run = suite3.launch_host("DO TASK", config, self.docs, sandbox, out, 30.0, 5.0, True, self.environ)
        self.assertEqual((run["returncode"], run["timedOut"], run["hostError"]), (0, False, None))
        self.assertTrue(run["isolationVerified"])
        self.assertTrue(os.path.isfile(run["isolation"]))
        self.assertIn("<prompt>", run["command"])

        meta = json.loads(Path(self.meta_path).read_text(encoding="utf-8"))
        self.assertTrue(meta["hasAgentsMd"])
        self.assertEqual(meta["agentsMd"], S.WARM_PREFACE + "Frozen Round 4 SKILL.\n")
        self.assertIn("unity-skills", meta["skillsJson"]["exclude"])
        self.assertIn("agy-fast", meta["pluginsJson"]["exclude"])
        self.assertNotIn("--effort", meta["argv"])
        self.assertEqual(meta["argv"][-2:], ["-p", "DO TASK"])

        # Harness files were removed from sandbox; agent output final.json remains for _collect_outputs.
        self.assertFalse(os.path.exists(os.path.join(sandbox, "AGENTS.md")))
        self.assertFalse(os.path.exists(os.path.join(sandbox, ".agents")))
        self.assertTrue(os.path.isfile(os.path.join(sandbox, "final.json")))

        events = suite3.read_stamped(run["stream"], run["stamps"])
        self.assertEqual([e["event"] for _t, e in events], ["init", "step_update", "result"])

    def test_launch_host_kills_hanging_agy_process_group(self):
        sandbox = os.path.join(self.tmp, "sandbox-hang")
        out = os.path.join(self.tmp, "out-hang")
        os.makedirs(sandbox)
        os.makedirs(out)
        config = suite3.configs("agy", ["neon-low"], None, cli.MODELS)[0]
        started = time.time()
        run = suite3.launch_host("DO TASK", config, self.docs, sandbox, out, 2.0, 5.0, False,
                                 dict(self.environ, FAKE_HANG="1"))
        self.assertLess(time.time() - started, 20.0)
        self.assertTrue(run["timedOut"])
        self.assertTrue(run["processCleanup"]["attempted"])
        self.assertTrue(run["processCleanup"]["ok"])
        # Even after timeout before result, step_update usage is still metered.
        row = M.parse(run["stream"], 8090, host="agy")
        self.assertEqual(row["tokens"]["source"], "step_update.usage")
        self.assertEqual(row["tokens"]["processed"], 230)

    def test_subject_run_collects_only_agent_outputs_and_cleans_sandbox(self):
        out = os.path.join(self.tmp, "v1-out")
        with mock.patch.dict(os.environ, self.environ, clear=True):
            result = S.run("Task at {docs}", NEON_MED, "medium", self.docs, out, 30.0, 5.0, warm=True, host="agy")
        self.assertEqual((result["returncode"], result["timedOut"], result["hostError"]), (0, False, None))
        self.assertTrue(result["isolationVerified"])
        self.assertEqual(result["answer"], {"ok": True})
        self.assertEqual([item["path"] for item in result["outputs"]], ["final.json"])


class FakeAgyAgent(object):
    """Drives the in-process usk_eval runner using an agy stream-json transcript."""

    def __init__(self, bench):
        self.bench = bench
        self.launches = 0

    def __call__(self, prompt, config, docs, sandbox, out_dir, timeout_s, budget_usd, warm, environ):
        self.launches += 1
        cid = "conv-suite-%d" % self.launches
        events = [(time.time(), agy_init(config.model, cid=cid))]
        step_idx = 0

        def emit_step(inp, out, think=0, cache_read=0, cmd=None):
            nonlocal step_idx
            time.sleep(0.01)
            step_idx += 1
            events.append((time.time(), agy_agent_step(step_idx, inp, out, think=think, cache_read=cache_read, cid=cid)))
            if cmd:
                step_idx += 1
                events.append((time.time(), agy_tool_step(step_idx, "run_command", {"CommandLine": cmd},
                                                          output="Command exited with code 0.\n", cid=cid)))

        line = prompt.strip().splitlines()[-1]
        argv = shlex.split(line)
        emit_step(100, 10, think=4, cmd=line)

        env = dict(self.bench.env, USK_EVAL_ENTRY=argv[2])
        runner = D.Runner(self.bench.project, environ=env, inproc=True)
        started = runner._inproc(argv[3:], None)
        assert started.ok, started.describe()
        runner.session = started.data["sessionId"]
        pack_dir = argv[argv.index("--pack-dir") + 1]
        packs = D.PackAccess(pack_dir=pack_dir, solutions_dir=os.path.join(pack_dir, "solutions"))
        agent = D.ScriptedAgent(runner, packs)
        totals = {"in": 100, "out": 10, "think": 4, "cache": 0}
        for _ in range(10):
            _res, attempt = agent.next()
            if attempt is None:
                break
            emit_step(1000, 120, think=50, cache_read=4000)
            totals["in"] += 1000
            totals["out"] += 120
            totals["think"] += 50
            totals["cache"] += 4000
            answer = packs.solutions(attempt.task_id).reference(agent.context(attempt))
            agent.write_answer(attempt, answer)
            emit_step(200, 20, think=5, cache_read=5000, cmd=attempt.submit_command)
            totals["in"] += 200
            totals["out"] += 20
            totals["think"] += 5
            totals["cache"] += 5000
            submitted = agent.submit(attempt)
            if submitted.data.get("stop"):
                break
        time.sleep(0.01)
        events.append((time.time(), agy_result(totals["in"], totals["out"], think=totals["think"],
                                               cache_read=totals["cache"], cid=cid)))
        run = {
            "host": config.host,
            "model": config.model,
            "effort": config.effort,
            "warm": warm,
            "returncode": 0,
            "timedOut": False,
            "hostError": None,
            "finalizationErrors": [],
            "command": ["agy", "--model", config.model, "-p", "<prompt>"],
            "processCleanup": {"attempted": False, "ok": True, "errors": []},
            "identity": None,
            "isolation": None,
            "isolationVerified": True,
            "wallSeconds": 0.1,
        }
        run.update(write_stamped(out_dir, events))
        return run


class AgyEndToEndSuite3Tests(unittest.TestCase):
    def setUp(self):
        self.b = Bench(self, stand_ins=False)
        self.b.test = self
        self.pack = E2EPack.create(os.path.join(self.b.tmp, "e2e"), tasks=("E01",))
        self.runs = os.path.join(self.b.tmp, "suite-runs")
        self.stage_root = os.path.join(self.b.tmp, "stage")
        patcher = mock.patch.object(suite3, "STAGE_ROOT", self.stage_root)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.lines = []
        self.agent = FakeAgyAgent(self.b)

    def test_suite3_runs_agy_host_and_records_metered_usage(self):
        args = argparse.Namespace(
            project=self.b.project, task=["E01"], private_dir=None, pack_dir=self.pack.pack_dir,
            solutions_dir=None, gate_file=os.path.join(self.b.tmp, "gate.json"), suite="agy-e2e",
            private_zip=None, host="agy", models=["neon-medium"], effort=None, track="ops",
            tier="basic", mode="strict", plan=None, reps=1, lang="en", timeout_factor=4.0,
            budget_usd=5.0, cold=False, force=True, wait_quiet=5.0, wait_lease=0.0, dry_run=False,
        )
        code = suite3.run_from_args(args, cli.GATE_INPUTS, cli.MODELS, out=self.lines.append,
                                    environ=self.b.env, inproc=True, launcher=self.agent,
                                    runs_dir=self.runs, agent_overrides=self.b.env,
                                    version_probe=lambda host, env: "1.5.29")
        self.assertEqual(code, 0, "\n".join(self.lines))
        ledger_path = os.path.join(self.runs, "agy-e2e", "ledger.jsonl")
        entries = store.read_jsonl(ledger_path)
        attempts = [e for e in entries if e.get("kind") == "attempt"]
        self.assertEqual(len(attempts), 1)
        attempt = attempts[0]
        self.assertEqual((attempt["host"], attempt["model"], attempt["effort"], attempt["status"]),
                         ("agy", NEON_MED, "default", "pass"))
        # Window covers step (1000+200) input, (120+20) output, (4000+5000) cacheRead, (50+5) reasoning.
        self.assertEqual(attempt["usage"], {"source": "stream", "processed": 1200 + 140 + 9000})

        result = self.b.result(attempt["sessionId"], attempt["attemptId"])
        self.assertEqual(result["usage"]["tokens"], {
            "input": 1200, "output": 140, "cacheRead": 9000, "cacheWrite": 0, "reasoning": 55,
            "processed": 10340,
        })
        self.assertEqual(result["usage"]["model"], {"values": [NEON_MED], "source": "provider-returned"})

        session = self.b.session(attempt["sessionId"])
        self.assertEqual(session["declared"]["host"], {"value": "other", "source": "batch"})
        self.assertEqual(session["declared"]["model"], {"value": NEON_MED, "source": "batch"})
        self.assertEqual(session["declared"]["hostVersion"], {"value": "1.5.29", "source": "batch"})

        cohort = store.read_json(os.path.join(self.runs, "agy-e2e", "cohort.json"))
        self.assertEqual(cohort["configurations"], [["agy", NEON_MED, "default"]])
        self.assertEqual(cohort["hostVersion"], "1.5.29")

    def test_suite3_dry_run_with_direct_model_id_and_cli_isolation_stop(self):
        args = argparse.Namespace(
            project=self.b.project, task=["E01"], private_dir=None, pack_dir=self.pack.pack_dir,
            solutions_dir=None, gate_file=os.path.join(self.b.tmp, "gate.json"), suite="agy-dry",
            private_zip=None, host="agy", models=[NEON_MED], effort=None, track="ops",
            tier="basic", mode="strict", plan=None, reps=1, lang="en", timeout_factor=4.0,
            budget_usd=5.0, cold=False, force=True, wait_quiet=5.0, wait_lease=0.0, dry_run=True,
        )
        lines = []
        code = suite3.run_from_args(args, cli.GATE_INPUTS, cli.MODELS, out=lines.append,
                                    environ=self.b.env, inproc=True, launcher=self.agent, runs_dir=self.runs)
        self.assertEqual(code, 0, "\n".join(lines))
        self.assertTrue(any("agy gemini-4-neon-medium effort default" in line for line in lines), lines)

        # v1 cli.cmd_suite stops with exit 2 if agy isolationVerified is False.
        from harness import runner as R
        v1_args = argparse.Namespace(tasks=["S01"], models=["neon-medium"], plan="pilot",
                                     suite="agy-iso", host="agy", force=True, dry_run=False,
                                     project="project", effort="high", cold=False)
        report = {"status": "invalid", "subject": {"isolationVerified": False},
                  "reasons": ["host_error: isolation"], "cleanup": {}}
        with tempfile.TemporaryDirectory() as tmp, \
             mock.patch.object(R, "RUNS_DIR", tmp), \
             mock.patch.object(R, "run_attempt", return_value=report) as attempt, \
             mock.patch.object(cli, "_gate_ok", return_value=True), \
             mock.patch.object(cli, "_check_cohort"), mock.patch.object(cli, "_estimate", return_value={}), \
             mock.patch("tasks.load", return_value=object()), mock.patch("builtins.print"):
            self.assertEqual(cli.cmd_suite(v1_args), 2)
        attempt.assert_called_once()


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
