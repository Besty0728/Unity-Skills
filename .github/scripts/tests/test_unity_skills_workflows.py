#!/usr/bin/env python3
"""Tests for --doctor, --bootstrap, --scout-project, visual diff helper, and --scenario-dir suite."""
from __future__ import annotations

import contextlib
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest import mock

from test_unity_skills_cli import load_cli


class WorkflowCliTests(unittest.TestCase):
    def setUp(self):
        self.cli = load_cli()
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)

    def make_unity_project(self, rel: str = "MyGame", *, deps=None, version: str = "6000.3.9f1") -> Path:
        proj = self.root / rel
        (proj / "ProjectSettings").mkdir(parents=True, exist_ok=True)
        (proj / "Packages").mkdir(parents=True, exist_ok=True)
        (proj / "Assets" / "Scripts").mkdir(parents=True, exist_ok=True)
        (proj / "ProjectSettings" / "ProjectVersion.txt").write_text(
            f"m_EditorVersion: {version}\n", encoding="utf-8"
        )
        manifest = {"dependencies": deps if deps is not None else {"com.unity.ugui": "2.0.0"}}
        (proj / "Packages" / "manifest.json").write_text(
            json.dumps(manifest, indent=2) + "\n", encoding="utf-8"
        )
        return proj

    def run_cli(self, argv):
        out = io.StringIO()
        with mock.patch.object(sys, "argv", ["unity_skills.py", *argv]), contextlib.redirect_stdout(out):
            try:
                self.cli.main()
                code = 0
            except SystemExit as exc:
                code = exc.code
        return code, json.loads(out.getvalue())

    def test_doctor_detects_nested_unity_project_and_missing_package(self):
        proj = self.make_unity_project("Client/UnityApp")
        with mock.patch.object(self.cli, "_probe_live_instances", return_value=[]), \
                mock.patch.object(self.cli, "_check_git_available", return_value={"available": True, "version": "git 2.45"}):
            code, report = self.run_cli(["--doctor", "--project", str(self.root)])
        self.assertEqual(code, 0)
        self.assertEqual(report["status"], "ok")
        self.assertFalse(report["ready"])
        self.assertEqual(len(report["unityProjects"]), 1)
        self.assertEqual(Path(report["unityProjects"][0]["path"]), proj.resolve())
        self.assertEqual(report["unityProjects"][0]["unityVersion"], "6000.3.9f1")
        self.assertFalse(report["unityProjects"][0]["hasUnitySkillsPackage"])
        self.assertIn("--bootstrap --apply", report["nextAction"])

    def test_bootstrap_dry_run_and_apply_preserve_manifest_and_write_signal(self):
        proj = self.make_unity_project("GameA")
        manifest_path = proj / "Packages" / "manifest.json"
        before = manifest_path.read_text(encoding="utf-8")

        # Default dry-run writes nothing
        with mock.patch.object(self.cli, "_check_git_available", return_value={"available": True, "version": "git 2.45"}):
            code, preview = self.run_cli(["--bootstrap", "--project", str(proj)])
        self.assertEqual(code, 0)
        self.assertEqual(preview["status"], "dry_run")
        self.assertFalse(preview["applied"])
        self.assertEqual(preview["dependencyEntry"][self.cli.UPM_PACKAGE_NAME], self.cli.UPM_STABLE_GIT_URL)
        self.assertEqual(manifest_path.read_text(encoding="utf-8"), before)
        self.assertFalse((proj / "Library" / "UnitySkills" / "bootstrap_autostart.json").exists())

        # Apply with --beta and --wait-seconds 0 writes manifest + signal cleanly
        with mock.patch.object(self.cli, "_check_git_available", return_value={"available": True, "version": "git 2.45"}):
            code, applied = self.run_cli(["--bootstrap", "--project", str(proj), "--beta", "--apply", "--wait-seconds", "0"])
        self.assertEqual(code, 0)
        self.assertEqual(applied["status"], "applied")
        self.assertTrue(applied["applied"])

        updated_manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        self.assertEqual(updated_manifest["dependencies"]["com.unity.ugui"], "2.0.0")
        self.assertEqual(updated_manifest["dependencies"][self.cli.UPM_PACKAGE_NAME], self.cli.UPM_BETA_GIT_URL)

        signal_path = proj / "Library" / "UnitySkills" / "bootstrap_autostart.json"
        self.assertTrue(signal_path.is_file())
        signal = json.loads(signal_path.read_text(encoding="utf-8"))
        self.assertEqual(signal["schemaVersion"], 1)
        self.assertEqual(signal["ttlSeconds"], 900)
        self.assertEqual(signal["source"], "skill-bootstrap")

        # Second run detects existing package and refuses to overwrite it
        code2, second = self.run_cli(["--bootstrap", "--project", str(proj), "--apply", "--wait-seconds", "0"])
        self.assertEqual(code2, 0)
        self.assertEqual(second["status"], "already_installed")
        self.assertFalse(second["applied"])

    def test_bootstrap_never_overwrites_existing_local_file_dependency(self):
        proj = self.make_unity_project("LocalPkg", deps={self.cli.UPM_PACKAGE_NAME: "file:../SkillsForUnity"})
        res = self.cli.bootstrap_project(proj, apply=True, wait_seconds=0)
        self.assertEqual(res["status"], "already_installed")
        self.assertEqual(res["existingSpec"], "file:../SkillsForUnity")

    def test_scout_project_generates_compliant_project_conventions_skill(self):
        proj = self.make_unity_project(
            "RPGWorld",
            deps={
                "com.unity.render-pipelines.universal": "17.0.3",
                "com.unity.inputsystem": "1.14.0",
                "com.cysharp.unitask": "2.5.11",
            },
        )
        (proj / "Assets" / "Scripts" / "Gameplay").mkdir(parents=True, exist_ok=True)
        (proj / "Assets" / "Scripts" / "Gameplay" / "RPG.Gameplay.asmdef").write_text(
            json.dumps({"name": "RPG.Gameplay", "references": ["UniTask"]}), encoding="utf-8"
        )
        (proj / "Assets" / "Scripts" / "Gameplay" / "PlayerController.cs").write_text(
            "namespace RPG.Gameplay\n{\n    public class PlayerController {}\n}\n", encoding="utf-8"
        )

        with mock.patch.object(self.cli, "_probe_live_instances", return_value=[]):
            code, res = self.run_cli(["--scout-project", "--project", str(proj), "--write-skill"])
        self.assertEqual(code, 0)
        self.assertTrue(res["written"])
        skill_path = Path(res["skillPath"])
        self.assertTrue(skill_path.is_file())
        raw = skill_path.read_bytes()
        self.assertFalse(raw.startswith(b"\xef\xbb\xbf"), "Generated SKILL.md must not have UTF-8 BOM.")
        text = raw.decode("utf-8")
        self.assertIn("name: unity-rpgworld-conventions", text)
        self.assertIn("URP", text)
        self.assertIn("RPG.Gameplay", text)
        self.assertIn("UniTask", text)

        # Without --force, refuses to overwrite existing skill
        with mock.patch.object(self.cli, "_probe_live_instances", return_value=[]):
            code2, res2 = self.run_cli(["--scout-project", "--project", str(proj), "--write-skill"])
        self.assertEqual(code2, 1)
        self.assertEqual(res2["status"], "exists")

    def test_scenario_template_metadata_stripping_and_suite_runner(self):
        suite_dir = self.root / "Tests" / "Scenarios"
        smoke = suite_dir / "01_smoke.scenario.json"
        code, created = self.run_cli(["--init-scenario", str(smoke)])
        self.assertEqual(code, 0)
        self.assertTrue(created["written"])

        ui_case = suite_dir / "02_ui.scenario.json"
        ui_case.write_text(json.dumps({
            "schemaVersion": 1,
            "name": "HUD Check",
            "description": "Verify HUD visibility",
            "tags": ["ui", "regression"],
            "executionMode": "play",
            "timeoutSeconds": 15,
            "captureOnFailure": True,
            "steps": [{"kind": "assert", "expected": True, "skill": "editor", "args": {"action": "get_state"}, "select": "isPlaying"}],
        }), encoding="utf-8")

        fake_client = mock.Mock()
        fake_client.verify_scenario.side_effect = [
            {"status": "passed", "passed": True, "jobId": "j1", "name": "01_smoke", "assertions": [{"passed": True}]},
            {"status": "failed", "passed": False, "jobId": "j2", "name": "HUD Check", "error": "Assertion failed.",
             "failureEvidence": {"screenshotPath": "Library/UnitySkills/visual-evidence/j2_failure.png"},
             "assertions": [{"passed": False}]},
        ]
        report_file = self.root / "suite-report.json"
        report = self.cli.run_scenario_suite(suite_dir, tag="regression", result_file=report_file, client=fake_client)
        self.assertFalse(report["passed"])
        self.assertEqual(report["total"], 2)
        self.assertEqual(report["passedCount"], 1)
        self.assertEqual(report["failedCount"], 1)
        self.assertEqual(report["results"][1]["failureEvidence"]["screenshotPath"],
                         "Library/UnitySkills/visual-evidence/j2_failure.png")
        self.assertTrue(report_file.is_file())

        # Verify local metadata keys are stripped before POSTing play_scenario:run
        editor = self.cli.UnitySkills(url="http://localhost:8091", expect_instance="Ed_1", timeout=5)
        self.addCleanup(editor._session.close)
        preview_resp = self.cli._HttpResponse(200, {"X-Unity-Instance": "Ed_1"},
                                              json.dumps({"status": "dryRun", "valid": False, "error": "stop"}).encode("utf-8"))
        with mock.patch.object(editor._session, "post", return_value=preview_resp) as post:
            editor.verify_scenario(json.loads(ui_case.read_text(encoding="utf-8")))
        posted_body = json.loads(post.call_args.kwargs["data"].decode("utf-8"))
        self.assertEqual(posted_body["action"], "run")
        self.assertTrue(posted_body["captureOnFailure"])
        for meta_key in ("name", "description", "tags", "schemaVersion"):
            self.assertNotIn(meta_key, posted_body)

    def test_capture_visual_diff_combines_compare_and_optional_occlusion(self):
        fake_client = mock.Mock()
        fake_client.call.side_effect = [
            {"success": True, "changedPixelRatio": 0.02, "diffPath": "Library/diff.png"},
            {"success": True, "occludedCount": 0},
        ]
        res = self.cli.capture_visual_diff("before.png", "after.png", diff_path="Library/diff.png",
                                           include_occlusion=True, client=fake_client)
        self.assertTrue(res["success"])
        self.assertEqual(res["occlusion"]["occludedCount"], 0)
        self.assertEqual(fake_client.call.call_count, 2)


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
