#!/usr/bin/env python3
"""Unit tests for .github/scripts/check_design_doc_freshness.py."""
from __future__ import annotations

import importlib.util
import json
import os
import sys
import tempfile
import unittest

SCRIPTS_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
REPO_ROOT = os.path.abspath(os.path.join(SCRIPTS_DIR, "..", ".."))


def _load_module():
    path = os.path.join(SCRIPTS_DIR, "check_design_doc_freshness.py")
    spec = importlib.util.spec_from_file_location("check_design_doc_freshness", path)
    mod = importlib.util.module_from_spec(spec)
    assert spec and spec.loader
    sys.modules[spec.name] = mod
    spec.loader.exec_module(mod)
    return mod


freshness = _load_module()


class SemverAndAnchorTests(unittest.TestCase):
    def test_compare_versions_handles_v_prefix_and_prereleases(self) -> None:
        self.assertEqual(freshness.compare_versions("v3.0.7", "3.0.7"), 0)
        self.assertEqual(freshness.compare_versions("3.1.0", "3.0.7"), 1)
        self.assertEqual(freshness.compare_versions("3.0.7", "3.1.0"), -1)
        self.assertEqual(freshness.compare_versions("3.1.0-beta.1", "3.1.0"), -1)
        self.assertEqual(freshness.compare_versions("6000.5", "6000.5.0"), 0)
        self.assertIsNone(freshness.compare_versions("not-a-ver", "1.0.0"))

    def test_parse_version_anchor_valid_and_invalid(self) -> None:
        doc = "# Foo\n\n<!-- version-anchor: pkg=com.unity.netcode.gameobjects ver=2.14.0 source=unity-registry major=2 -->\n"
        anchor, err = freshness.parse_version_anchor("netcode-design", "skills/netcode-design/MODULE.md", doc)
        self.assertIsNone(err)
        self.assertIsNotNone(anchor)
        assert anchor is not None
        self.assertEqual(anchor.pkg, "com.unity.netcode.gameobjects")
        self.assertEqual(anchor.ver, "2.14.0")
        self.assertEqual(anchor.source, "unity-registry")
        self.assertEqual(anchor.major, 2)

        missing, err2 = freshness.parse_version_anchor("foo-design", "x.md", "# No anchor\n")
        self.assertIsNone(missing)
        self.assertIn("Missing", err2 or "")

        bad_src, err3 = freshness.parse_version_anchor(
            "foo-design", "x.md", "<!-- version-anchor: pkg=a ver=1.0.0 source=bogus -->"
        )
        self.assertIsNone(bad_src)
        self.assertIn("Unknown", err3 or "")

        missing_repo, err4 = freshness.parse_version_anchor(
            "foo-design", "x.md", "<!-- version-anchor: pkg=a ver=1.0.0 source=github-release -->"
        )
        self.assertIsNone(missing_repo)
        self.assertIn("repo", err4 or "")


class FetcherAndAuditTests(unittest.TestCase):
    def _mock_http(self, url: str):
        if url == "https://packages.unity.com/com.unity.netcode.gameobjects":
            return {
                "dist-tags": {"latest": "2.14.0"},
                "versions": {"2.13.3": {}, "2.14.0": {}, "2.15.0-pre.1": {}, "3.2.1": {}},
            }
        if url == "https://packages.unity.com/com.unity.addressables":
            return {"dist-tags": {"latest": "5.1.0"}, "versions": {"5.0.0": {}, "5.1.0": {}}}
        if url == "https://package.openupm.com/com.tuyoogame.yooasset":
            return {"dist-tags": {"latest": "3.0.7"}}
        if url == "https://api.github.com/repos/focus-creative-games/hybridclr_unity/tags?per_page=30":
            return [{"name": "v9.1.0"}, {"name": "v9.0.3"}, {"name": "v9.2.0-beta.1"}]
        if url == "https://api.github.com/repos/Cysharp/R3/releases?per_page=20":
            return [{"tag_name": "1.3.1", "prerelease": False, "draft": False}]
        if url == "https://raw.githubusercontent.com/EsotericSoftware/spine-runtimes/4.3/spine-unity/Assets/Spine/package.json":
            return {"name": "com.esotericsoftware.spine.spine-unity", "version": "4.3.124"}
        if url == "https://api.github.com/repos/liangxiegame/QFramework/commits?per_page=30":
            return [
                {"commit": {"message": "release v1.0.261\n\ndetails"}},
                {"commit": {"message": "release v1.0.259"}},
            ]
        raise AssertionError(f"Unexpected URL: {url}")

    def test_fetch_latest_version_for_all_source_kinds(self) -> None:
        cases = [
            (
                freshness.VersionAnchor("netcode-design", "x", "com.unity.netcode.gameobjects", "2.14.0", "unity-registry", major=2),
                "2.14.0",
            ),
            (
                freshness.VersionAnchor("addressables-design", "x", "com.unity.addressables", "5.0.0", "unity-registry"),
                "5.1.0",
            ),
            (
                freshness.VersionAnchor("yooasset-design", "x", "com.tuyoogame.yooasset", "3.0.7", "openupm"),
                "3.0.7",
            ),
            (
                freshness.VersionAnchor("hybridclr-design", "x", "com.code-philosophy.hybridclr", "9.1.0", "github-tag", repo="focus-creative-games/hybridclr_unity"),
                "9.1.0",
            ),
            (
                freshness.VersionAnchor("r3-design", "x", "com.cysharp.r3", "1.3.1", "github-release", repo="Cysharp/R3"),
                "1.3.1",
            ),
            (
                freshness.VersionAnchor(
                    "spine-design",
                    "x",
                    "com.esotericsoftware.spine.spine-unity",
                    "4.3.124",
                    "github-package-json",
                    repo="EsotericSoftware/spine-runtimes",
                    ref="4.3",
                    path="spine-unity/Assets/Spine/package.json",
                ),
                "4.3.124",
            ),
            (
                freshness.VersionAnchor("qframework-design", "x", "qframework", "1.0.261", "github-commit-release", repo="liangxiegame/QFramework"),
                "1.0.261",
            ),
        ]
        for anchor, expected in cases:
            latest, _ = freshness.fetch_latest_version(anchor, http_get_json=self._mock_http)
            self.assertEqual(latest, expected, msg=f"Failed for {anchor.module}")

    def test_audit_detects_drift_and_manual_and_missing(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            skills = os.path.join(tmp, freshness.SKILLS_REL_DIR)
            for mod, body in [
                (
                    "addressables-design",
                    "# Addr\n<!-- version-anchor: pkg=com.unity.addressables ver=5.0.0 source=unity-registry -->\n",
                ),
                (
                    "netcode-design",
                    "# NGO\n<!-- version-anchor: pkg=com.unity.netcode.gameobjects ver=2.14.0 source=unity-registry major=2 -->\n",
                ),
                (
                    "fmod-design",
                    "# FMOD\n<!-- version-anchor: pkg=com.fmod.unity ver=2.03.0 source=manual note=fmod-portal -->\n",
                ),
                ("broken-design", "# No anchor here\n"),
            ]:
                mdir = os.path.join(skills, mod)
                os.makedirs(mdir)
                with open(os.path.join(mdir, "MODULE.md"), "w", encoding="utf-8") as fh:
                    fh.write(body)

            results = freshness.audit_freshness(tmp, offline=False, http_get_json=self._mock_http)
            by_mod = {r.module: r for r in results}
            self.assertEqual(by_mod["addressables-design"].status, "drift")
            self.assertEqual(by_mod["addressables-design"].latest, "5.1.0")
            self.assertEqual(by_mod["netcode-design"].status, "up_to_date")
            self.assertEqual(by_mod["fmod-design"].status, "manual")
            self.assertEqual(by_mod["broken-design"].status, "missing_anchor")

            md = freshness.render_markdown(results, "2026-12-07T00:00:00Z")
            self.assertIn("addressables-design", md)
            self.assertIn("**drift**", md)

    def test_repo_all_design_docs_pass_offline_anchor_audit(self) -> None:
        results = freshness.audit_freshness(REPO_ROOT, offline=True)
        summary = freshness.summarize_results(results)
        # 18 *-design modules + unity-cli = 19 tracked modules
        self.assertGreaterEqual(summary["total"], 19)
        self.assertEqual(summary["missing_anchor"], 0, msg=[r.to_dict() for r in results if r.status == "missing_anchor"])
        self.assertEqual(summary["invalid_anchor"], 0, msg=[r.to_dict() for r in results if r.status == "invalid_anchor"])

    def test_cli_offline_writes_json_and_markdown(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            json_out = os.path.join(tmp, "out.json")
            md_out = os.path.join(tmp, "out.md")
            rc = freshness.main([REPO_ROOT, "--offline", "--json-out", json_out, "--markdown-out", md_out])
            self.assertEqual(rc, 0)
            with open(json_out, "r", encoding="utf-8") as fh:
                payload = json.load(fh)
            self.assertEqual(payload["summary"]["missing_anchor"], 0)
            self.assertEqual(payload["summary"]["invalid_anchor"], 0)
            self.assertTrue(os.path.isfile(md_out))


if __name__ == "__main__":
    unittest.main()

# Producer:Betsy
