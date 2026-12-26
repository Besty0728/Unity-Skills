#!/usr/bin/env python3
"""Tests for the CI check scripts: each must pass a small valid tree and fail the cases it exists to catch,
including the silent one -- a walk that scans nothing, or misses files git tracks, must not print "passed".

    python3 -m unittest discover -s .github/scripts/tests -t .github/scripts/tests
"""
from __future__ import annotations

import json
import os
import subprocess
import sys
import tempfile
import unittest

SCRIPTS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def run_script(name: str, repo: str, *args: str) -> subprocess.CompletedProcess:
    env = os.environ.copy()
    env["PYTHONIOENCODING"] = "utf-8"
    return subprocess.run(
        [sys.executable, "-B", os.path.join(SCRIPTS, name), repo, *args],
        capture_output=True,
        text=True,
        encoding="utf-8",
        env=env,
    )


def write(repo: str, rel: str, text: str) -> None:
    path = os.path.join(repo, rel)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def meta(guid: str) -> str:
    return f"fileFormatVersion: 2\nguid: {guid}\n"


def git_init(repo: str) -> None:
    for args in (["init", "-q"], ["add", "-A"], ["-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "fixture"]):
        subprocess.run(["git", "-C", repo, *args], check=True, capture_output=True)


class MetaCheckTests(unittest.TestCase):
    def test_valid_tree_passes(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/Editor/A.cs", "class A {}\n")
            write(repo, "SkillsForUnity/Editor/A.cs.meta", meta("0" * 31 + "1"))
            result = run_script("check_meta_files.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_empty_scan_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            os.makedirs(os.path.join(repo, "SkillsForUnity"))
            result = run_script("check_meta_files.py", repo)
            self.assertNotEqual(result.returncode, 0, "scanning nothing must not pass")
            self.assertIn("scanned 0 files", result.stdout)

    def test_walk_missing_tracked_files_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/Editor/A.cs", "class A {}\n")
            write(repo, "SkillsForUnity/Editor/A.cs.meta", meta("0" * 31 + "1"))
            # Tracked by git, but inside a directory name the walker excludes.
            write(repo, "SkillsForUnity/Temp/B.cs", "class B {}\n")
            write(repo, "SkillsForUnity/Temp/B.cs.meta", meta("0" * 31 + "2"))
            git_init(repo)
            result = run_script("check_meta_files.py", repo)
            self.assertNotEqual(result.returncode, 0, result.stdout)
            self.assertIn("git tracks", result.stdout)

    def test_missing_meta_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/Editor/A.cs", "class A {}\n")
            self.assertNotEqual(run_script("check_meta_files.py", repo).returncode, 0)

    def test_duplicate_guid_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            for name in ("A", "B"):
                write(repo, f"SkillsForUnity/Editor/{name}.cs", "class X {}\n")
                write(repo, f"SkillsForUnity/Editor/{name}.cs.meta", meta("a" * 32))
            self.assertNotEqual(run_script("check_meta_files.py", repo).returncode, 0)

    @staticmethod
    def tree_with_tilde_folders(repo: str) -> None:
        write(repo, "SkillsForUnity/Editor/A.cs", "class A {}\n")
        write(repo, "SkillsForUnity/Editor/A.cs.meta", meta("0" * 31 + "1"))
        # Unity never imports a folder whose name ends in "~", so nothing below it carries a .meta.
        write(repo, "SkillsForUnity/Evaluation~/pack/manifest.json", "{}\n")
        write(repo, "SkillsForUnity/unity-skills~/scripts/Sample.cs", "class Sample {}\n")

    def test_tilde_folders_need_no_meta(self):
        with tempfile.TemporaryDirectory() as repo:
            self.tree_with_tilde_folders(repo)
            result = run_script("check_meta_files.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_tracked_files_in_tilde_folders_are_not_missed_files(self):
        with tempfile.TemporaryDirectory() as repo:
            self.tree_with_tilde_folders(repo)
            git_init(repo)
            result = run_script("check_meta_files.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_meta_files_in_tilde_folders_are_not_scanned(self):
        with tempfile.TemporaryDirectory() as repo:
            self.tree_with_tilde_folders(repo)
            write(repo, "SkillsForUnity/Evaluation~/stray.cs.meta", meta("0" * 31 + "1"))
            git_init(repo)
            result = run_script("check_meta_files.py", repo)
            self.assertEqual(result.returncode, 0, "a .meta Unity never reads cannot clash with a real GUID\n" + result.stdout)

    def test_only_a_trailing_tilde_hides_a_folder(self):
        with tempfile.TemporaryDirectory() as repo:
            self.tree_with_tilde_folders(repo)
            write(repo, "SkillsForUnity/Editor/a~b/B.json", "{}\n")
            result = run_script("check_meta_files.py", repo)
            self.assertNotEqual(result.returncode, 0, "a '~' inside the folder name hides nothing")
            self.assertIn("a~b/B.json", result.stdout)
            self.assertNotIn("Evaluation~", result.stdout)
            self.assertNotIn("unity-skills~", result.stdout)

    def run_with_guid(self, guid: str, *flags: str) -> subprocess.CompletedProcess:
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/Editor/A.cs", "class A {}\n")
            write(repo, "SkillsForUnity/Editor/A.cs.meta", meta(guid))
            env = {**os.environ, "PYTHONIOENCODING": "utf-8"}
            return subprocess.run([sys.executable, "-B", os.path.join(SCRIPTS, "check_meta_files.py"), repo, *flags],
                                  capture_output=True, text=True, encoding="utf-8", env=env)

    def assert_heuristic(self, guid: str, pattern: str):
        warned = self.run_with_guid(guid)
        self.assertEqual(warned.returncode, 0, "heuristics warn only by default\n" + warned.stdout)
        self.assertIn("疑似伪 GUID", warned.stdout)
        self.assertIn(pattern, warned.stdout)
        self.assertNotEqual(self.run_with_guid(guid, "--strict").returncode, 0)

    def test_random_guid_is_clean(self):
        result = self.run_with_guid("4a81947acf6349c4b37a44f35a71d7e8", "--strict")
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertNotIn("疑似伪 GUID（", result.stdout)

    def test_sequential_guid_flagged(self):
        self.assert_heuristic("3f9b01234c7e4a5d8e2f6b1c9d0a7e35", "sequential:0123@4")

    def test_interleaved_guid_flagged(self):
        self.assert_heuristic("7e9fa1b2c3d4f0e85a6b93c47d2e8f1a", "interleave:a1b2c3d4@4")

    def test_repeated_guid_flagged(self):
        self.assert_heuristic("3f9b7c1e4a5dffff8e2f6b1c9d0a7e35", "repeat:ffff@12")

    def test_abcdef_guid_flagged(self):
        self.assert_heuristic("7e9f3a52abcdef905b7c4e81d6a2f3b0", "abcdef@8")

    def test_wrong_length_guid_flagged(self):
        self.assert_heuristic("4a81947acf6349c4b37a44f35a71d7", "length:30")

    def test_blacklisted_guid_fails_without_strict(self):
        result = self.run_with_guid("a2f7ae0675bf4fb478a0a1df7a3f6c64")
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertIn("已知冲突 GUID", result.stdout)
        self.assertIn("com.coplaydev.unity-mcp", result.stdout)


class LocaleCheckTests(unittest.TestCase):
    @staticmethod
    def locales(repo: str, keys: dict) -> None:
        for name in ("en.json", "zh-CN.json", "ru.json"):
            write(repo, f"SkillsForUnity/Editor/Locales/{name}", json.dumps(keys))

    def test_valid_tree_passes(self):
        with tempfile.TemporaryDirectory() as repo:
            self.locales(repo, {"greeting": "hi"})
            write(repo, "SkillsForUnity/Editor/UI/A.cs", 'var s = SkillsLocalization.Get("greeting");\n')
            result = run_script("check_locales.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_no_key_references_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            self.locales(repo, {"greeting": "hi"})
            write(repo, "SkillsForUnity/Editor/UI/A.cs", "class A {}\n")
            result = run_script("check_locales.py", repo)
            self.assertNotEqual(result.returncode, 0, "finding no references at all means the matcher broke")

    def test_no_cs_files_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            self.locales(repo, {"greeting": "hi"})
            self.assertNotEqual(run_script("check_locales.py", repo).returncode, 0)

    def test_missing_key_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            self.locales(repo, {"greeting": "hi"})
            write(repo, "SkillsForUnity/Editor/UI/A.cs", 'var s = SkillsLocalization.Get("farewell");\n')
            self.assertNotEqual(run_script("check_locales.py", repo).returncode, 0)

    def test_misaligned_locales_fail(self):
        with tempfile.TemporaryDirectory() as repo:
            self.locales(repo, {"greeting": "hi"})
            write(repo, "SkillsForUnity/Editor/Locales/ru.json", json.dumps({}))
            write(repo, "SkillsForUnity/Editor/UI/A.cs", 'var s = SkillsLocalization.Get("greeting");\n')
            self.assertNotEqual(run_script("check_locales.py", repo).returncode, 0)


class FrontmatterCheckTests(unittest.TestCase):
    def setUp(self):
        try:
            import yaml  # noqa: F401
        except ImportError:
            self.skipTest("PyYAML is not installed for this interpreter")

    def test_no_skill_docs_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            self.assertNotEqual(run_script("check_skill_frontmatter.py", repo).returncode, 0)

    def test_oversized_description_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: x\ndescription: " + "d" * 1025 + "\n---\n")
            self.assertNotEqual(run_script("check_skill_frontmatter.py", repo).returncode, 0)

    def test_valid_doc_passes(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: x\ndescription: short\n---\nbody\n")
            result = run_script("check_skill_frontmatter.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_skill_md_under_skills_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: x\ndescription: short\n---\nbody\n")
            write(repo, "SkillsForUnity/unity-skills~/skills/x/SKILL.md", "# x\n")
            write(repo, "SkillsForUnity/unity-skills~/skills/y/deep/SKILL.md", "# y\n")
            result = run_script("check_skill_frontmatter.py", repo)
            self.assertNotEqual(result.returncode, 0, result.stdout)
            self.assertIn("skills/x/SKILL.md", result.stdout)
            self.assertIn("skills/y/deep/SKILL.md", result.stdout)

    def test_module_and_index_names_pass(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: x\ndescription: short\n---\nbody\n")
            write(repo, "SkillsForUnity/unity-skills~/skills/INDEX.md", "# index\n")
            write(repo, "SkillsForUnity/unity-skills~/skills/x/MODULE.md", "# x\n")
            result = run_script("check_skill_frontmatter.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_project_skill_docs_are_validated(self):
        for root in (".claude", ".agents"):
            with self.subTest(root=root), tempfile.TemporaryDirectory() as repo:
                write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: x\ndescription: short\n---\nbody\n")
                write(repo, f"{root}/skills/x/SKILL.md", "---\nname: x\ndescription: " + "d" * 1025 + "\n---\nbody\n")
                result = run_script("check_skill_frontmatter.py", repo)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(f"{root}/skills/x/SKILL.md", result.stdout)

    def test_eval_skill_and_new_rules_are_validated(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: unity-skills\ndescription: short\n---\nbody\n")
            write(repo, "SkillsForUnity/unity-skills-eval~/SKILL.md", "---\nname: Bad_Name\ndescription: short\n---\nbody\n")
            result = run_script("check_skill_frontmatter.py", repo)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("Bad_Name", result.stdout)

            write(repo, "SkillsForUnity/unity-skills-eval~/SKILL.md", "---\nname: unity-skills-eval\ndescription: short\n---\nbody\n")
            write(repo, "SkillsForUnity/unity-skills-eval~/agents/openai.yaml", "policy:\n  allow_implicit_invocation: false\n")
            result = run_script("check_skill_frontmatter.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

            write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: unity-skills\ndescription: short\ncompatibility: " + "c" * 501 + "\n---\nbody\n")
            self.assertNotEqual(run_script("check_skill_frontmatter.py", repo).returncode, 0)

    def test_skills_sh_config_validates_paths_and_enforces_internal_metadata(self):
        with tempfile.TemporaryDirectory() as repo:
            write(repo, "skills.sh.json", json.dumps({"paths": ["./SkillsForUnity"]}) + "\n")
            write(repo, "SkillsForUnity/unity-skills~/SKILL.md", "---\nname: unity-skills\ndescription: short\n---\nbody\n")
            write(repo, "SkillsForUnity/unity-skills-eval~/SKILL.md", "---\nname: unity-skills-eval\ndescription: short\n---\nbody\n")
            write(repo, ".claude/skills/skillcheck/SKILL.md", "---\nname: skillcheck\ndescription: short\n---\nbody\n")
            missing_internal = run_script("check_skill_frontmatter.py", repo)
            self.assertNotEqual(missing_internal.returncode, 0)
            self.assertIn("metadata.internal: true", missing_internal.stdout)

            write(repo, "SkillsForUnity/unity-skills-eval~/SKILL.md",
                  "---\nname: unity-skills-eval\ndescription: short\nmetadata:\n  internal: true\n---\nbody\n")
            write(repo, ".claude/skills/skillcheck/SKILL.md",
                  "---\nname: skillcheck\ndescription: short\nmetadata:\n  internal: true\n---\nbody\n")
            ok = run_script("check_skill_frontmatter.py", repo)
            self.assertEqual(ok.returncode, 0, ok.stdout + ok.stderr)

            write(repo, "skills.sh.json", json.dumps({"paths": ["SkillsForUnity"]}) + "\n")
            bad_path = run_script("check_skill_frontmatter.py", repo)
            self.assertNotEqual(bad_path.returncode, 0)
            self.assertIn("skills.sh.json", bad_path.stdout)


class ProjectSkillSyncTests(unittest.TestCase):
    NAMES = ("skillcheck", "metacheck", "updateversion", "release")

    @classmethod
    def write_sources(cls, repo: str) -> None:
        for name in cls.NAMES:
            write(repo, f".claude/skills/{name}/SKILL.md",
                  f"---\nname: {name}\ndescription: Test {name}\nargument-hint: \"[--fix]\"\n"
                  "allowed-tools: Bash(git status:*), Read\n---\n\n"
                  f"# {name}\n\nBody for {name}.\n")

    @classmethod
    def generate(cls, repo: str) -> None:
        cls.write_sources(repo)
        result = run_script("sync_project_skills.py", repo, "--write")
        if result.returncode != 0:
            raise AssertionError(result.stdout + result.stderr)

    def test_write_generates_minimal_frontmatter_and_check_passes(self):
        with tempfile.TemporaryDirectory() as repo:
            self.write_sources(repo)
            result = run_script("sync_project_skills.py", repo, "--write")
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            for name in self.NAMES:
                with open(os.path.join(repo, ".agents", "skills", name, "SKILL.md"), encoding="utf-8") as handle:
                    content = handle.read()
                self.assertIn(f"name: {name}\ndescription: Test {name}", content)
                self.assertIn(f"# {name}\n\nBody for {name}.", content)
                self.assertNotIn("argument-hint", content)
                self.assertNotIn("allowed-tools", content)
            result = run_script("sync_project_skills.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_missing_sources_fail(self):
        with tempfile.TemporaryDirectory() as repo:
            self.assertNotEqual(run_script("sync_project_skills.py", repo).returncode, 0)

    def test_missing_mirror_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            self.generate(repo)
            os.remove(os.path.join(repo, ".agents", "skills", "release", "SKILL.md"))
            result = run_script("sync_project_skills.py", repo)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn(".agents/skills/release/SKILL.md", result.stderr)

    def test_body_drift_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            self.generate(repo)
            with open(os.path.join(repo, ".agents", "skills", "metacheck", "SKILL.md"), "a", encoding="utf-8") as handle:
                handle.write("drift\n")
            result = run_script("sync_project_skills.py", repo)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("stale mirror", result.stderr)

    def test_invalid_source_frontmatter_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            self.write_sources(repo)
            write(repo, ".claude/skills/skillcheck/SKILL.md", "---\nname: skillcheck\n---\nbody\n")
            result = run_script("sync_project_skills.py", repo, "--write")
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("description", result.stderr)

    def test_write_preserves_internal_metadata_in_mirrors(self):
        with tempfile.TemporaryDirectory() as repo:
            for name in self.NAMES:
                write(repo, f".claude/skills/{name}/SKILL.md",
                      f"---\nname: {name}\ndescription: Test {name}\nmetadata:\n  internal: true\n---\n\n# {name}\n")
            result = run_script("sync_project_skills.py", repo, "--write")
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            for name in self.NAMES:
                with open(os.path.join(repo, ".agents", "skills", name, "SKILL.md"), encoding="utf-8") as handle:
                    content = handle.read()
                self.assertIn("metadata:\n  internal: true\n", content)
            self.assertEqual(run_script("sync_project_skills.py", repo).returncode, 0)


class ProjectVersionCheckTests(unittest.TestCase):
    @staticmethod
    def anchors(repo: str, versions: dict) -> None:
        write(repo, "SkillsForUnity/Editor/Skills/Core/SkillsLogger.cs",
              f'    public const string Version = "{versions["logger"]}";\n')
        write(repo, "SkillsForUnity/package.json", json.dumps({"version": versions["package"]}))
        write(repo, "SkillsForUnity/unity-skills~/scripts/unity_skills.py", f'__version__ = "{versions["python"]}"\n')
        write(repo, "AGENTS.md", f"| Version | {versions['agents']} |\n")
        write(repo, "CHANGELOG.md", f"# Changelog\n\n## [Unreleased]\n\n## [{versions['changelog']}] - 2026-01-01\n")

    def test_consistent_anchors_pass(self):
        with tempfile.TemporaryDirectory() as repo:
            self.anchors(repo, dict.fromkeys(("logger", "package", "python", "agents", "changelog"), "1.2.3"))
            result = run_script("check_project_version.py", repo)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_one_drifting_anchor_fails(self):
        with tempfile.TemporaryDirectory() as repo:
            versions = dict.fromkeys(("logger", "package", "python", "agents", "changelog"), "1.2.3")
            versions["python"] = "1.2.4"
            self.anchors(repo, versions)
            self.assertNotEqual(run_script("check_project_version.py", repo).returncode, 0)


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
